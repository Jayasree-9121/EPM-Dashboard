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
    /// Reads the job console: GET jobdefinitions, then run the read-only JOBCONSOLE_EXPORT job (the same export the
    /// Job Console page offers), download its CSV, parse every row into a <see cref="Job"/> and join it to its definition.
    /// Covers every status unless Sync:RunningOnly is on. It does not run any real rule or job.
    /// </summary>
    private async Task<List<Job>> GetJobsForApplicationAsync(
        HttpClient http, EpmEnvironmentOptions env, string app, CancellationToken ct)
    {
        var definitions = await GetJobDefinitionsAsync(http, env, app, ct);
        var jobTypes = definitions.Keys
            .Select(k => k.Type.ToUpperInvariant()).Where(t => t.Length > 0).Distinct().ToList();

        var runningOnly = syncOptions.Value.RunningOnly;
        var csv = await ExportJobConsoleAsync(http, env, app, jobTypes, runningOnly, syncOptions.Value.Days, ct);
        var records = JobConsoleCsv.Parse(csv);
        if (records.Count > 0)
            logger.LogInformation("Job console export columns for {Environment}/{Application}: {Columns}",
                env.ApplicationName, app, string.Join(" | ", records[0].Keys));

        return records
            .Select(r => JobConsoleCsv.ToJob(env.ApplicationName, app, r, definitions, runningOnly))
            .Where(j => !j.Type.Equals("JOBCONSOLE_EXPORT", StringComparison.OrdinalIgnoreCase)) // our own export job
            .ToList();
    }

    /// <summary>Runs JOBCONSOLE_EXPORT for the last <paramref name="days"/> days and returns the CSV text.</summary>
    private static async Task<string> ExportJobConsoleAsync(
        HttpClient http, EpmEnvironmentOptions env, string app, IReadOnlyList<string> jobTypes,
        bool runningOnly, int days, CancellationToken ct)
    {
        var baseName = $"epmdash_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N")[..6]}";
        var jobsPath = $"/HyperionPlanning/rest/{env.ApiVersion}/applications/{Uri.EscapeDataString(app)}/jobs";

        var payload = new
        {
            jobType = "JOBCONSOLE_EXPORT",
            jobName = "EPM Dashboard job console export",
            parameters = new Dictionary<string, string>
            {
                ["fileName"] = baseName + ".csv",
                ["ndays"] = Math.Max(1, days).ToString(),
                ["jobTypes"] = jobTypes.Count > 0 ? string.Join(",", jobTypes) : "all",
                ["jobStatusCodes"] = runningOnly ? "1" : "all", // 1 = Processing
                ["exportErrorDetails"] = "false"
            }
        };

        using var started = await SendJsonAsync(http, env, HttpMethod.Post, jobsPath, payload, ct);
        var exportJobId = GetString(started.RootElement, "jobId") ?? GetString(started.RootElement, "jobID")
            ?? throw new InvalidOperationException("Job console export did not return a job id.");

        // Wait for the export job (status -1 = in progress, 0 = success).
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (true)
        {
            using var st = await GetJsonAsync(http, env, $"{jobsPath}/{exportJobId}", ct);
            var code = GetInt(st.RootElement, "status");
            if (code == 0) break;
            if (code is not null and not -1)
                throw new InvalidOperationException(
                    $"Job console export failed: {GetString(st.RootElement, "details") ?? "status " + code}");
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Job console export did not finish in 2 minutes.");
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }

        // The docs do not name the ZIP, so try the likely spellings of the requested file name.
        foreach (var candidate in new[] { baseName + ".csv", baseName + ".zip", baseName + ".csv.zip", baseName })
        {
            var bytes = await TryDownloadAsync(http, env, candidate, ct);
            if (bytes is not null) return JobConsoleCsv.ExtractCsv(bytes);
        }

        throw new InvalidOperationException(
            $"Job console export finished but its file could not be downloaded (tried names based on '{baseName}').");
    }

    /// <summary>GET /interop/rest/11.1.2.3.600/applicationsnapshots/{file}/contents; null if the file is not found.</summary>
    private static async Task<byte[]?> TryDownloadAsync(
        HttpClient http, EpmEnvironmentOptions env, string fileName, CancellationToken ct)
    {
        using var request = CreateRequest(env, HttpMethod.Get,
            $"/interop/rest/11.1.2.3.600/applicationsnapshots/{Uri.EscapeDataString(fileName)}/contents");
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        // Errors can come back as 200 with a JSON body.
        if (response.Content.Headers.ContentType?.MediaType == "application/json") return null;
        return bytes;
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
