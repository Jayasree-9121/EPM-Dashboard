using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EPM_Dashboard.Server.Data;
using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Contracts;
using Microsoft.Extensions.Options;
using Environment = EPM_Dashboard.Server.Domain.Environment;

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
    IDataAccessProvider data,
    IOptions<EPM_Dashboard.Server.Services.SyncOptions> syncOptions,
    ILogger<EpmClient> logger) : IEpmClient
{
    public const string HttpClientName = "epm";
    private const int PageSize = 100;

    /// <summary>Environments come from dbo.Environment (Name, Env_URL); credentials and overrides from configuration.</summary>
    private async Task<List<EpmEnvironmentOptions>> LoadEnvironmentsAsync(CancellationToken ct)
    {
        var environments = await data.GetItemsAsync<Environment>("SELECT ID AS Id, Name, Env_URL AS URL FROM dbo.Environment WHERE IsActive = 1", new { });

        var result = new List<EpmEnvironmentOptions>();
        foreach (var row in environments.Where(r => !string.IsNullOrWhiteSpace(r.URL)))
        {
            result.Add(new EpmEnvironmentOptions
            {
                ApplicationName = row.Name,
                URL = row.URL,
                ApiVersion = "v3",
                Username = options.CurrentValue.Username,
                Password = options.CurrentValue.Password
            });
        }
        return result;
    }

    public async Task<JobsSnapshot> GetJobsAsync(CancellationToken cancellationToken)
    {
        var environments = await LoadEnvironmentsAsync(cancellationToken);

        if (environments.Count == 0)
        {
            logger.LogWarning("No EPM environments found in dbo.Environment (or configuration); nothing to fetch.");
            return new JobsSnapshot([], []);
        }
            
        var results = await Task.WhenAll(environments.Select(env => FetchEnvironmentAsync(env, cancellationToken)));

        return new JobsSnapshot(results.SelectMany(r => r.Jobs).ToList(),results.Select(r => r.Status).ToList());
    }

    public async Task<UserActivitySnapshot> GetUserActivityAsync(int hours, CancellationToken cancellationToken)
    {
        var environments = await LoadEnvironmentsAsync(cancellationToken);
        var results = await Task.WhenAll(environments.Select(env => FetchActivityAsync(env, hours, cancellationToken)));
        return new UserActivitySnapshot(
            results.SelectMany(r => r.Items).OrderByDescending(a => a.Timestamp ?? DateTimeOffset.MinValue).ToList(),
            results.Select(r => r.Status).ToList());
    }

    /// <summary>Read-only GET against the configured activity resource; one environment failing only marks that environment.</summary>
    private async Task<(IReadOnlyList<UserActivity> Items, EnvironmentActivityStatus Status)> FetchActivityAsync(
        EpmEnvironmentOptions env, int hours, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient(HttpClientName);
            var since = DateTimeOffset.UtcNow.AddHours(-Math.Max(1, hours));
            // User Login Report: synchronous GET, all users, dates are UTC days (YYYY-MM-DD), max 120 days.
            var from = since.UtcDateTime.ToString("yyyy-MM-dd");
            var to = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd");
            var path = $"{options.CurrentValue.ActivityPath}?from_date={from}&to_date={to}";
            var items = new List<UserActivity>();

            using var doc = await GetJsonAsync(http, env, path, ct);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Number && st.GetInt32() != 0)
            {
                var msg = root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                    ? $"{GetString(err, "errorcode")}: {GetString(err, "errormessage")}"
                    : "EPM returned a failure status.";
                throw new InvalidOperationException(msg);
            }
            if (root.TryGetProperty("details", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var when = GetActivityTime(item, "accessdateandtime");
                    if (when is not null && when < since) continue;
                    items.Add(new UserActivity(
                        env.ApplicationName,
                        GetString(item, "userlogin") ?? "(unknown)",
                        "Login",
                        when,
                        GetString(item, "ipaddress"),
                        null));
                }
            }

            return (items, new EnvironmentActivityStatus(env.ApplicationName, true, null, items.Count));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read user activity from EPM environment {Environment}", env.ApplicationName);
            return ([], new EnvironmentActivityStatus(env.ApplicationName, false, ex.Message, 0));
        }
    }

    /// <summary>The login report writes times as text, e.g. "July 3, 2025 11:34:33 UTC".</summary>
    private static DateTimeOffset? GetActivityTime(JsonElement e, string name)
    {
        var text = GetString(e, name)?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (DateTimeOffset.TryParseExact(text, "MMMM d, yyyy HH:mm:ss 'UTC'", inv,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)) return dt;
        return DateTimeOffset.TryParse(text.Replace(" UTC", ""), inv,
            System.Globalization.DateTimeStyles.AssumeUniversal, out dt) ? dt : null;
    }

    private async Task<(IReadOnlyList<Job> Jobs, EnvironmentStatus Status)> FetchEnvironmentAsync(EpmEnvironmentOptions env, CancellationToken ct)
    {
        try
        {
            var http = httpClientFactory.CreateClient(HttpClientName);
            var apps = await GetApplicationNamesAsync(http, env, ct);

            var perApp = await Task.WhenAll(apps.Select(app => GetJobsForApplicationAsync(http, env, app, ct)));
            var jobs = perApp.SelectMany(j => j).ToList();

            return (jobs, new EnvironmentStatus(env.ApplicationName, true, null, DateTimeOffset.UtcNow, jobs.Count));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read jobs from EPM environment {Environment}", env.ApplicationName);
            return ([], new EnvironmentStatus(env.ApplicationName, false, ex.Message, DateTimeOffset.UtcNow, 0));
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

    /// <summary>
    /// Read-only: GET jobdefinitions and GET jobs?limit=&amp;offset= only. Nothing is ever POSTed, so the sync never
    /// creates a job in the EPM job console. Jobs already running in Oracle are returned (everything if RunningOnly is off).
    /// </summary>
    private async Task<List<Job>> GetJobsForApplicationAsync(
        HttpClient http, EpmEnvironmentOptions env, string app, CancellationToken ct)
    {
        var definitions = await GetJobDefinitionsAsync(http, env, app, ct);
        var runningOnly = syncOptions.Value.RunningOnly;
        var jobs = new List<Job>();
        var offset = 0;
        var hasMore = true;

        while (hasMore)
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
                    count++;
                    var job = ToJob(env.ApplicationName, app, item, definitions);
                    // Skip console-export jobs left behind by earlier syncs, and finished jobs when only running ones are wanted.
                    if (job.Type.Equals("JOBCONSOLE_EXPORT", StringComparison.OrdinalIgnoreCase)) continue;
                    if (runningOnly && job.Status != JobStatus.Running) continue;
                    jobs.Add(job);
                }
            }

            hasMore = root.TryGetProperty("hasMore", out var hm) && hm.ValueKind == JsonValueKind.True && count > 0;
            offset += count;
        }

        return jobs;
    }

    private static Job ToJob(
        string environment, string app, JsonElement item, Dictionary<(string Type, string Name), string> definitions)
    {
        var rawCode = GetInt(item, "status");
        var text = GetString(item, "descriptiveStatus");
        var name = GetString(item, "jobName") ?? "(unnamed)";
        var type = GetString(item, "jobType") ?? "Unknown";

        var status = EpmStatusMapper.Map(text);
        if (status == JobStatus.Unknown && rawCode == -1) status = JobStatus.Running; // -1 = in progress
        definitions.TryGetValue((type.ToLowerInvariant(), name.ToLowerInvariant()), out var definitionJson);

        return new Job(
            Id: GetString(item, "jobId") ?? GetString(item, "id") ?? Guid.NewGuid().ToString("N"),
            Environment: environment,
            Application: app,
            Name: name,
            Type: type,
            Status: status,
            RawStatusCode: rawCode,
            RawStatusText: text,
            StartTime: GetTime(item, "startTime"),
            EndTime: GetTime(item, "endTime"),
            User: GetString(item, "user") ?? GetString(item, "userName"),
            Details: GetString(item, "details"),
            DefinitionJson: definitionJson,
            StatusJson: item.GetRawText());
    }

    /// <summary>Oracle returns epoch milliseconds or a date string; accept both.</summary>
    private static DateTimeOffset? GetTime(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var ms) && ms > 0)
            return DateTimeOffset.FromUnixTimeMilliseconds(ms);
        if (p.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(p.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
            return dt;
        return null;
    }

    /// <summary>
    /// GET /HyperionPlanning/rest/{ver}/applications/{app}/jobdefinitions
    /// Returns each definition's raw JSON keyed by (jobType, jobName), so every property Oracle sends is kept.
    /// A failure here is logged and the statuses are still fetched, just without definition data.
    /// </summary>
    private async Task<Dictionary<(string Type, string Name), string>> GetJobDefinitionsAsync(
        HttpClient http, EpmEnvironmentOptions env, string app, CancellationToken ct)
    {
        var result = new Dictionary<(string, string), string>();
        try
        {
            var offset = 0;
            var hasMore = true;
            while (hasMore)
            {
                var path = $"/HyperionPlanning/rest/{env.ApiVersion}/applications/{Uri.EscapeDataString(app)}/jobdefinitions" +
                           $"?limit={PageSize}&offset={offset}";
                using var doc = await GetJsonAsync(http, env, path, ct);
                var root = doc.RootElement;

                var count = 0;
                if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in items.EnumerateArray())
                    {
                        count++;
                        var key = (
                            (GetString(item, "jobType") ?? "").ToLowerInvariant(),
                            (GetString(item, "jobName") ?? "").ToLowerInvariant());
                        result[key] = item.GetRawText();
                    }
                }

                hasMore = root.TryGetProperty("hasMore", out var hm) && hm.ValueKind == JsonValueKind.True && count > 0;
                offset += count;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not read job definitions for {Environment}/{Application}", env.ApplicationName, app);
        }
            
        return result;
    }

    private static HttpRequestMessage CreateRequest(EpmEnvironmentOptions env, HttpMethod method, string path)
    {
        var baseUri = new Uri(env.URL.TrimEnd('/') + "/");
        var request = new HttpRequestMessage(method, new Uri(baseUri, path.TrimStart('/')));
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{env.Username}:{env.Password}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static Task<JsonDocument> GetJsonAsync(
        HttpClient http, EpmEnvironmentOptions env, string path, CancellationToken ct) =>
        SendJsonAsync(http, env, HttpMethod.Get, path, null, ct);

    private static async Task<JsonDocument> SendJsonAsync(
        HttpClient http, EpmEnvironmentOptions env, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = CreateRequest(env, method, path);
        if (body is not null) request.Content = JsonContent.Create(body);

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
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
}
