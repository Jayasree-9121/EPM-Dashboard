using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Epm;
using Microsoft.Extensions.Options;

namespace EPM_Dashboard.Server.Services;

public sealed record JobQuery(
    string? Environment,
    string? Application,
    JobStatus? Status,
    int Hours);

/// <summary>
/// Serves job data to the API. Snapshots are cached briefly so browser refreshes never
/// translate into Oracle calls (protects rate limits and keeps credentials server-side).
/// </summary>
public sealed class JobsService(IEpmClient client, IOptionsMonitor<EpmOptions> options)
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
            _cached = await client.GetJobsAsync(ct);
            _cachedAt = DateTimeOffset.UtcNow;
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<Job>> QueryAsync(JobQuery q, CancellationToken ct)
    {
        var snapshot = await GetSnapshotAsync(ct);
        return Filter(snapshot.Jobs, q)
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
}
