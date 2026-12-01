using Dapper;
using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Data;
using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Epm;
using EPM_Dashboard.Server.Services;
using Microsoft.Extensions.Options;
using Environment = EPM_Dashboard.Server.Domain.Environment;

namespace EPM_Dashboard.Server.Providers;

public sealed record JobQuery(string? Environment, string? Application,JobStatus? Status, int Hours);

/// <summary>
/// Serves job data to the API. Snapshots are cached briefly so browser refreshes never
/// translate into Oracle calls (protects rate limits and keeps credentials server-side).
/// </summary>
public sealed class JobsService(
    IDataAccessProvider dataAccessProvider, JobSyncService sync, IOptionsMonitor<EpmOptions> options)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private JobsSnapshot? _cached;
    private DateTimeOffset _cachedAt;

    public async Task<JobsSnapshot> GetSnapshotAsync(CancellationToken ct)
    {
        var ttl = TimeSpan.FromSeconds(Math.Max(0, options.CurrentValue.CacheSeconds));
        if (_cached is not null && DateTimeOffset.UtcNow - _cachedAt < ttl) return _cached;

        await _gate.WaitAsync(ct);
        try
        {
            if (_cached is not null && DateTimeOffset.UtcNow - _cachedAt < ttl) return _cached;
            _cached = await LoadFromDatabaseAsync(ct);
            _cachedAt = DateTimeOffset.UtcNow;
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The UI reads the synced table, never Oracle: each Oracle read is a job-console export on the pod,
    /// so it must run on the sync schedule, not on every browser refresh.
    /// </summary>
    private async Task<JobsSnapshot> LoadFromDatabaseAsync(CancellationToken ct)
    {
        var rows = (await dataAccessProvider.GetItemsAsync<JobRecord>("SELECT * FROM dbo.Job", new { })).ToList();

        var jobs = rows.Select(r => new Job(
            Id: r.JobId, Environment: r.Environment, Application: r.Application,
            Name: r.JobName, Type: r.JobType, Status: r.Status,
            RawStatusCode: r.RawStatusCode, RawStatusText: r.RawStatusText,
            StartTime: r.StartTime, EndTime: r.EndTime, User: r.UserName, Details: r.Details)).ToList();

        var envNames = (await dataAccessProvider.GetItemsAsync<string>("SELECT Name FROM dbo.Environment WHERE IsActive = 1", new { }))
            .Union(rows.Select(r => r.Environment), StringComparer.OrdinalIgnoreCase)
            .ToList();
        var lastSync = rows.Count > 0 ? rows.Max(r => r.LastSyncedUtc) : DateTimeOffset.UtcNow;
        var last = sync.LastEnvironments;

        var environments = envNames.Select(name =>
        {
            var s = last?.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var count = jobs.Count(j => j.Environment.Equals(name, StringComparison.OrdinalIgnoreCase));
            return new EnvironmentStatus(name, s?.Reachable ?? true, s?.Error, s?.LastRefreshedUtc ?? lastSync, count);
        }).ToList();

        return new JobsSnapshot(jobs, environments);
    }

    /// <summary>Every job stored in the table, newest first. No filtering.</summary>
    public async Task<IReadOnlyList<Job>> GetAllJobsAsync(CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        return snapshot.Jobs
            .OrderByDescending(j => j.StartTime ?? DateTimeOffset.MinValue)
            .ToList();
    }

    public async Task<Summary> SummarizeAsync(JobQuery q, CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        var jobs = Filter(snapshot.Jobs, q with { Status = null }).ToList();

        var counts = Enum.GetValues<JobStatus>()
            .Select(s => new StatusCount(s, jobs.Count(j => j.Status == s)))
            .ToList();

        return new Summary(jobs.Count, counts, q.Hours, DateTimeOffset.UtcNow);
    }

    private static IEnumerable<Job> Filter(IEnumerable<Job> jobs, JobQuery q)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-Math.Max(1, q.Hours));

        foreach (var job in jobs)
        {
            // Running jobs are always relevant, regardless of when they started.
            if (job.Status != JobStatus.Running && (job.StartTime ?? DateTimeOffset.MinValue) < cutoff) continue;
            if (!string.IsNullOrEmpty(q.Environment) &&
                !job.Environment.Equals(q.Environment, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrEmpty(q.Application) &&
                !job.Application.Equals(q.Application, StringComparison.OrdinalIgnoreCase)) continue;
            if (q.Status is not null && job.Status != q.Status) continue;
            yield return job;
        }
    }

    public async Task<IEnumerable<Environment>> GetEnvironments()
    {
        try
        {
            return await dataAccessProvider.GetItemsAsync<Environment>(
                "SELECT ID AS Id, Name, Env_URL AS URL FROM dbo.Environment WHERE IsActive = 1", new { });
        }
        catch (Exception)
        {
            return [];
        }
    }
}
