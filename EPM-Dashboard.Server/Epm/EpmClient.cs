using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EPM_Dashboard.Server.Domain;
using Microsoft.Extensions.Options;

namespace EPM_Dashboard.Server.Epm;

/// <summary>
/// Reads job data from the Oracle EPM Cloud REST API:
///   GET /HyperionPlanning/rest/{ver}/applications
///   GET /HyperionPlanning/rest/{ver}/applications/{app}/jobs?limit=&amp;offset=
/// Each environment is isolated: one unreachable pod only marks that environment as failed.
/// </summary>
public sealed class EpmClient(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<EpmOptions> options,
    ILogger<EpmClient> logger) : IEpmClient
{
    public const string HttpClientName = "epm";
    private const int PageSize = 100;

    public async Task<JobsSnapshot> GetJobsAsync(CancellationToken cancellationToken)
    {
        var environments = options.CurrentValue.Environments;

        var results = await Task.WhenAll(
            environments.Select(env => FetchEnvironmentAsync(env, cancellationToken)));

        return new JobsSnapshot(
            results.SelectMany(r => r.Jobs).ToList(),
            results.Select(r => r.Status).ToList());
    }

    private async Task<(IReadOnlyList<Job> Jobs, EnvironmentStatus Status)> FetchEnvironmentAsync(
        EpmEnvironmentOptions env, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient(HttpClientName);
            var apps = env.Applications.Count > 0
                ? env.Applications
                : await GetApplicationNamesAsync(http, env, ct);

            var perApp = await Task.WhenAll(apps.Select(app => GetJobsForApplicationAsync(http, env, app, ct)));
            var jobs = perApp.SelectMany(j => j).ToList();

            return (jobs, new EnvironmentStatus(env.Name, true, null, DateTimeOffset.UtcNow, jobs.Count));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read jobs from EPM environment {Environment}", env.Name);
            return ([], new EnvironmentStatus(env.Name, false, ex.Message, DateTimeOffset.UtcNow, 0));
        }
    }

    private async Task<List<string>> GetApplicationNamesAsync(
        HttpClient http, EpmEnvironmentOptions env, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(http, env, $"/HyperionPlanning/rest/{env.ApiVersion}/applications", ct);
        var names = new List<string>();
        if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                var name = GetString(item, "name");
                if (!string.IsNullOrEmpty(name)) names.Add(name);
            }
        }
        return names;
    }

    private async Task<List<Job>> GetJobsForApplicationAsync(
        HttpClient http, EpmEnvironmentOptions env, string app, CancellationToken ct)
    {
        var jobs = new List<Job>();
        var offset = 0;
        var hasMore = true;

        while (hasMore && jobs.Count < env.MaxJobsPerApplication)
        {
            var path = $"/HyperionPlanning/rest/{env.ApiVersion}/applications/{Uri.EscapeDataString(app)}/jobs" +
                       $"?limit={PageSize}&offset={offset}";
            using var doc = await GetJsonAsync(http, env, path, ct);
            var root = doc.RootElement;

            var count = 0;
            if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    jobs.Add(ToJob(env.Name, app, item));
                    count++;
                }
            }

            hasMore = root.TryGetProperty("hasMore", out var hm) && hm.ValueKind == JsonValueKind.True && count > 0;
            offset += count;
        }

        return jobs;
    }

    private static async Task<JsonDocument> GetJsonAsync(
        HttpClient http, EpmEnvironmentOptions env, string path, CancellationToken ct)
    {
        var baseUri = new Uri(env.BaseUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, path.TrimStart('/')));
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{env.Username}:{env.Password}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static Job ToJob(string environment, string app, JsonElement item)
    {
        var rawCode = GetInt(item, "status");
        var text = GetString(item, "descriptiveStatus");

        return new Job(
            Id: GetString(item, "jobId") ?? GetString(item, "id") ?? Guid.NewGuid().ToString("N"),
            Environment: environment,
            Application: app,
            Name: GetString(item, "jobName") ?? "(unnamed)",
            Type: GetString(item, "jobType") ?? "Unknown",
            Status: EpmStatusMapper.Map(rawCode, text),
            RawStatusCode: rawCode,
            RawStatusText: text,
            StartTime: GetTime(item, "startTime"),
            EndTime: GetTime(item, "endTime"),
            User: GetString(item, "user") ?? GetString(item, "userName"),
            Details: GetString(item, "details"));
    }

    private static string? GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p)
            ? p.ValueKind switch
            {
                JsonValueKind.String => p.GetString(),
                JsonValueKind.Number => p.GetRawText(),
                _ => null
            }
            : null;

    private static int? GetInt(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n)) return n;
        if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out var s)) return s;
        return null;
    }

    /// <summary>Oracle may return epoch milliseconds or a date string; accept both. Verify in Phase 0.</summary>
    private static DateTimeOffset? GetTime(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var ms) && ms > 0)
            return DateTimeOffset.FromUnixTimeMilliseconds(ms);
        if (p.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(p.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var dt))
            return dt;
        return null;
    }
}
