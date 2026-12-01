using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Providers;

/// <summary>Thrown while the very first load from EPM is still running (there is nothing to serve yet).</summary>
public class JobsLoadingException() : Exception("Jobs are still being loaded from Oracle EPM. Try again shortly.");

/// <summary>
/// Holds the full EPM job list in memory for <c>Epm:CacheHours</c> (default 5). Loading (which can take minutes, because
/// collecting status runs every job) happens in the background: when the snapshot expires the previous one keeps being
/// served until the new one is ready. Clients only ever receive one page at a time.
/// </summary>
public class JobCache : IJobCache
{
    private sealed record Snapshot(IReadOnlyList<JobModel> Jobs, IReadOnlyList<string> Applications,
        IReadOnlyDictionary<string, string> Errors, DateTime LoadedUtc, DateTime ExpiresUtc);

    private readonly IJobProvider _provider;
    private readonly ILogger<JobCache> _logger;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly TimeSpan _ttl;
    private readonly object _lock = new();

    private Snapshot? _snapshot;       // latest data, possibly past ExpiresUtc (stale)
    private bool _loading;
    private string? _lastError;        // set when a load failed and there is no snapshot to fall back on

    public JobCache(IJobProvider provider, IConfiguration config, ILogger<JobCache> logger, IHostApplicationLifetime lifetime)
    {
        _provider = provider;
        _logger = logger;
        _lifetime = lifetime;
        _ttl = TimeSpan.FromHours(config.GetValue("Epm:CacheHours", 5.0));
    }

    public Task<PagedResult<JobModel>> QueryAsync(JobQuery q, CancellationToken ct = default)
    {
        var snap = Current();
        var pageSize = Math.Clamp(q.PageSize, 1, 200);
        var matches = Filter(snap.Jobs, q.Application, q.Status, q.Search).ToList();

        var totalPages = Math.Max(1, (int)Math.Ceiling(matches.Count / (double)pageSize));
        var page = Math.Clamp(q.Page, 1, totalPages);
        var items = matches.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<JobModel>(items, page, pageSize, matches.Count, totalPages));
    }

    public Task<JobSummary> SummarizeAsync(string? application, CancellationToken ct = default)
    {
        var counts = Filter(Current().Jobs, application, null, null)
            .GroupBy(j => j.State)
            .Select(g => new StatusCount(g.Key, g.Count()))
            .ToList();
        return Task.FromResult(new JobSummary(counts.Sum(c => c.Count), counts));
    }

    public Task<IReadOnlyList<string>> GetApplicationsAsync(CancellationToken ct = default)
        => Task.FromResult(Current().Applications);

    public CacheInfo GetInfo()
    {
        lock (_lock)
        {
            var s = _snapshot;
            return s is null
                ? new CacheInfo(false, null, null, 0, 0, new Dictionary<string, string>(), _loading, _lastError)
                : new CacheInfo(true, s.LoadedUtc, s.ExpiresUtc, s.Jobs.Count, s.Applications.Count, s.Errors, _loading, null);
        }
    }

    /// <summary>Starts a reload in the background and returns immediately; the old data stays available meanwhile.</summary>
    public Task RefreshAsync(CancellationToken ct = default)
    {
        StartLoad();
        return Task.CompletedTask;
    }

    public Task WarmAsync(CancellationToken ct = default)
    {
        StartLoad();
        return Task.CompletedTask;
    }

    private static IEnumerable<JobModel> Filter(IReadOnlyList<JobModel> jobs, string? app, string? status, string? search)
    {
        IEnumerable<JobModel> q = jobs;
        if (!string.IsNullOrWhiteSpace(app))
            q = q.Where(j => string.Equals(j.Application, app, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(j => string.Equals(j.State, status, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(j => j.JobName.Contains(search, StringComparison.OrdinalIgnoreCase)
                          || j.JobType.Contains(search, StringComparison.OrdinalIgnoreCase));
        return q;
    }

    /// <summary>The snapshot to serve. Kicks off a reload if it is missing/expired; throws only if there is nothing at all.</summary>
    private Snapshot Current()
    {
        Snapshot? snap;
        string? error;
        lock (_lock) { snap = _snapshot; error = _lastError; }

        if (snap is null || DateTime.UtcNow >= snap.ExpiresUtc) StartLoad();
        if (snap is not null) return snap;

        if (error is not null)
        {
            lock (_lock) _lastError = null; // the reload started above gets a fresh chance
            throw new InvalidOperationException(error);
        }
        throw new JobsLoadingException();
    }

    private void StartLoad()
    {
        IReadOnlyList<JobModel>? previous;
        lock (_lock)
        {
            if (_loading) return;
            _loading = true;
            previous = _snapshot?.Jobs;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                _logger.LogInformation("Loading jobs from EPM");
                var result = await _provider.LoadAllAsync(previous, _lifetime.ApplicationStopping);
                var now = DateTime.UtcNow;
                var snap = new Snapshot(
                    result.Jobs,
                    result.Jobs.Select(j => j.Application).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList(),
                    result.Errors,
                    now,
                    // If some applications failed, keep the partial data only briefly so they are retried soon.
                    now + (result.Errors.Count > 0 ? TimeSpan.FromMinutes(Math.Min(5, _ttl.TotalMinutes)) : _ttl));
                lock (_lock) { _snapshot = snap; _lastError = null; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Loading jobs from EPM failed");
                lock (_lock) { if (_snapshot is null) _lastError = ex.Message; }
            }
            finally
            {
                lock (_lock) _loading = false;
            }
        });
    }
}

/// <summary>Starts the first load at startup so the first user does not wait for EPM.</summary>
public class JobCacheWarmup(IJobCache cache) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => cache.WarmAsync(stoppingToken);
}
