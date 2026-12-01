using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Providers;

/// <summary>
/// Reads applications and job definitions from the Oracle EPM Planning REST API.
/// Every list is fetched in pages (limit/offset) and applications are processed with bounded parallelism,
/// so request size stays flat no matter how many applications or runs exist.
/// </summary>
public class JobProvider : IJobProvider
{
    public const string HttpClientName = "epm";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<JobProvider> _logger;
    private readonly string _apiVersion;
    private readonly string[] _configuredApps;
    private readonly int _pageSize;
    private readonly int _maxParallelApps;
    private readonly bool _collectStatus;
    private readonly int _maxParallelJobs;
    private readonly int _statusWaitSeconds;
    private readonly JsonObject? _extraPayload;

    public JobProvider(IHttpClientFactory httpClientFactory, ILogger<JobProvider> logger, IConfiguration config)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _apiVersion = config["Epm:ApiVersion"] ?? "v3";
        // Optional explicit list; when empty, every application is discovered from the EPM API.
        _configuredApps = config.GetSection("Epm:Applications").Get<string[]>() ?? [];
        _pageSize = Math.Clamp(config.GetValue("Epm:PageSize", 500), 1, 1000);
        _maxParallelApps = Math.Clamp(config.GetValue("Epm:MaxParallelApplications", 4), 1, 16);
        // WARNING: collecting status POSTs to .../jobs, which starts every job. Set Epm:CollectStatus=false to only list definitions.
        _collectStatus = config.GetValue("Epm:CollectStatus", true);
        _maxParallelJobs = Math.Clamp(config.GetValue("Epm:MaxParallelJobs", 1), 1, 16);
        _statusWaitSeconds = Math.Clamp(config.GetValue("Epm:StatusWaitSeconds", 180), 0, 3600);
        var extra = config["Epm:JobParameters"];
        _extraPayload = string.IsNullOrWhiteSpace(extra) ? null : JsonNode.Parse(extra) as JsonObject;
    }

    public async Task<JobLoadResult> LoadAllAsync(IReadOnlyList<JobModel>? previous = null, CancellationToken ct = default)
    {
        var http = _httpClientFactory.CreateClient(HttpClientName);
        var root = $"HyperionPlanning/rest/{_apiVersion}/applications";

        var apps = _configuredApps.Length > 0
            ? _configuredApps.ToList()
            : (await GetAllPagesAsync<EpmApplication>(http, o => new HttpRequestMessage(HttpMethod.Get, Paged(root, o)), ct))
                .Select(a => a.Name).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // Jobs seen Running last time keep their jobId and are polled, not started a second time.
        var inFlight = (previous ?? []).Where(j => j.JobId is > 0 && j.State == "Running")
            .GroupBy(j => $"{j.Application}/{j.JobType}/{j.JobName}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var jobs = new ConcurrentBag<JobModel>();
        var errors = new ConcurrentDictionary<string, string>();

        await Parallel.ForEachAsync(apps,
            new ParallelOptions { MaxDegreeOfParallelism = _maxParallelApps, CancellationToken = ct },
            async (app, token) =>
            {
                try
                {
                    foreach (var j in await LoadApplicationAsync(http, $"{root}/{Uri.EscapeDataString(app)}", app, inFlight, token))
                        jobs.Add(j);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load jobs for EPM application {App}", app);
                    errors[app] = ex.Message;
                }
            });

        var sorted = jobs
            .OrderBy(j => j.Application, StringComparer.OrdinalIgnoreCase)
            .ThenBy(j => j.JobName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _logger.LogInformation("Loaded {Jobs} jobs from {Apps} EPM applications ({Failed} failed)", sorted.Count, apps.Count, errors.Count);
        return new JobLoadResult(sorted, errors);
    }

    private async Task<List<JobModel>> LoadApplicationAsync(HttpClient http, string path, string app,
        Dictionary<string, JobModel> inFlight, CancellationToken ct)
    {
        var defs = await GetAllPagesAsync<JobModel>(http,
            o => new HttpRequestMessage(HttpMethod.Get, Paged($"{path}/jobdefinitions", o)), ct);
        foreach (var job in defs) job.Application = app;

        if (_collectStatus)
        {
            // EPM has no bulk status API. The only way to get a jobId/status is POST .../jobs, which STARTS the job.
            // Default is one at a time: EPM rejects concurrent import/export jobs ("Maximum OLU process count exceeded").
            var toStart = new List<JobModel>();
            foreach (var job in defs)
            {
                if (inFlight.TryGetValue($"{app}/{job.JobType}/{job.JobName}", out var prev))
                {
                    job.JobId = prev.JobId; job.Status = prev.Status; job.DescriptiveStatus = prev.DescriptiveStatus;
                    job.Details = prev.Details; job.Links = prev.Links;
                }
                else toStart.Add(job);
            }
            await Parallel.ForEachAsync(toStart,
                new ParallelOptions { MaxDegreeOfParallelism = _maxParallelJobs, CancellationToken = ct },
                (job, token) => new ValueTask(SubmitAsync(http, path, job, token)));

            // Jobs are usually still processing right after the POST: poll their status (read-only GET) until they
            // finish or Epm:StatusWaitSeconds elapses. Anything still running is shown as Running until the next refresh.
            var deadline = DateTime.UtcNow.AddSeconds(_statusWaitSeconds);
            while (true)
            {
                var running = defs.Where(j => j.JobId is > 0 && j.State == "Running").ToList();
                if (running.Count == 0 || DateTime.UtcNow >= deadline) break;
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, Math.Max(1, (deadline - DateTime.UtcNow).TotalSeconds))), ct);
                await Parallel.ForEachAsync(running,
                    new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                    (job, token) => new ValueTask(RefreshStatusAsync(http, path, job, token)));
            }
        }
        return defs;
    }

    /// <summary>POST .../jobs with {jobName, jobType} (+ optional Epm:JobParameters) and copy jobId/status onto the job.</summary>
    private async Task SubmitAsync(HttpClient http, string path, JobModel job, CancellationToken ct)
    {
        try
        {
            var body = new JsonObject { ["jobName"] = job.JobName, ["jobType"] = job.JobType };
            if (_extraPayload is not null)
                foreach (var (k, v) in _extraPayload) body[k] ??= v?.DeepClone();

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{path}/jobs")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            };
            using var res = await http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            Apply(job, text, res.IsSuccessStatusCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not get status for job {Job}", job.JobName);
            job.DescriptiveStatus = "Error";
            job.Details = ex.Message;
        }
    }

    private async Task RefreshStatusAsync(HttpClient http, string path, JobModel job, CancellationToken ct)
    {
        try
        {
            using var res = await http.GetAsync($"{path}/jobs/{job.JobId}", ct);
            if (res.IsSuccessStatusCode) Apply(job, await res.Content.ReadAsStringAsync(ct), true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Status refresh failed for job {Job}", job.JobName);
        }
    }

    private static string Truncate(string s) => s.Length <= 500 ? s : s[..500];

    private static void Apply(JobModel job, string json, bool ok)
    {
        try
        {
            var r = JsonSerializer.Deserialize<JobModel>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (r is not null)
            {
                if (r.JobId is > 0) job.JobId = r.JobId;
                job.Status = r.Status;
                job.DescriptiveStatus = r.DescriptiveStatus;
                job.Details = r.Details ?? (r.JobId is null or <= 0 ? Truncate(json) : null);
                job.Links = r.Links ?? [];
                return;
            }
        }
        catch (JsonException) { /* not a job payload */ }
        if (!ok) { job.DescriptiveStatus = "Error"; job.Details = json; }
    }

    private string Paged(string url, int offset) =>
        $"{url}{(url.Contains('?') ? '&' : '?')}limit={_pageSize}&offset={offset}";

    /// <summary>Follows limit/offset until EPM reports no more pages (or returns a short page).</summary>
    private async Task<List<T>> GetAllPagesAsync<T>(HttpClient http, Func<int, HttpRequestMessage> request, CancellationToken ct)
    {
        var all = new List<T>();
        for (var offset = 0; ; offset += _pageSize)
        {
            using var req = request(offset);
            using var res = await http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"EPM {req.Method} {req.RequestUri} returned {(int)res.StatusCode}: {body}");
            }
            var page = await res.Content.ReadFromJsonAsync<JobDefinition<T>>(cancellationToken: ct);
            var items = page?.Items ?? [];
            all.AddRange(items);
            if (items.Count == 0 || !(page?.HasMore ?? items.Count >= _pageSize)) break;
        }
        return all;
    }
}
