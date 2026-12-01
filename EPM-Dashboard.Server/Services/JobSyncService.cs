using EPM_Dashboard.Server.Data;
using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Epm;
using Microsoft.EntityFrameworkCore;

namespace EPM_Dashboard.Server.Services;

public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    /// <summary>Runs the background sync. The manual POST /api/sync endpoint works either way.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>true = only jobs that are running now (phase 1). false = every job that started today, any status.</summary>
    public bool RunningOnly { get; set; } = true;

    /// <summary>Each sync runs one export job per application on the pod, so keep this modest.</summary>
    public int IntervalMinutes { get; set; } = 15;
}

public sealed record SyncResult(
    DateTimeOffset FromLocalMidnight,
    int Fetched,
    int Inserted,
    int Updated,
    IReadOnlyList<EnvironmentStatus> Environments);

/// <summary>
/// Pulls today's jobs from every configured EPM environment/application and upserts them into SQL Server.
/// "Today" is the server's local calendar day.
/// </summary>
public sealed class JobSyncService(
    IEpmClient client,
    IDbContextFactory<EpmDbContext> dbFactory,
    Microsoft.Extensions.Options.IOptions<SyncOptions> syncOptions,
    ILogger<JobSyncService> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Environment reachability from the most recent sync (null before the first one).</summary>
    public IReadOnlyList<EnvironmentStatus>? LastEnvironments { get; private set; }

    public async Task<SyncResult> SyncTodayAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct); // never run two syncs at once
        try
        {
            var todayStart = new DateTimeOffset(DateTime.Today);
            var snapshot = await client.GetJobsAsync(ct);

            foreach (var env in snapshot.Environments.Where(e => !e.Reachable))
                logger.LogWarning("EPM environment {Environment} unreachable during sync: {Error}", env.Name, env.Error);

            LastEnvironments = snapshot.Environments;

            // The console export is already limited to running jobs from the last day; a row whose start time
            // could not be parsed is kept (it is running now), anything that started before today is dropped.
            // De-duplicate on the natural key in case Oracle returns a job twice.
            var todays = snapshot.Jobs
                .Where(j => j.StartTime is null || j.StartTime >= todayStart)
                .GroupBy(j => (j.Environment, j.Application, j.Id))
                .Select(g => g.Last())
                .ToList();

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var now = DateTimeOffset.UtcNow;

            // Existing rows for today's window, indexed by key.
            var existing = await db.Jobs
                .Where(r => r.StartTime == null || r.StartTime >= todayStart)
                .ToDictionaryAsync(r => (r.Environment, r.Application, r.JobId), ct);

            int inserted = 0, updated = 0;
            foreach (var job in todays)
            {
                var key = (job.Environment, job.Application, job.Id);
                if (!existing.TryGetValue(key, out var row))
                {
                    row = new JobRecord
                    {
                        Environment = job.Environment,
                        Application = job.Application,
                        JobId = job.Id,
                        FirstSeenUtc = now
                    };
                    db.Jobs.Add(row);
                    inserted++;
                }
                else
                {
                    updated++;
                }

                row.JobName = job.Name;
                row.JobType = job.Type;
                row.UserName = job.User;
                row.DefinitionJson = job.DefinitionJson;
                row.StatusJson = job.StatusJson;
                row.Status = job.Status;
                row.RawStatusCode = job.RawStatusCode;
                row.RawStatusText = job.RawStatusText;
                row.StartTime = job.StartTime;
                row.EndTime = job.EndTime;
                row.Details = job.Details;
                row.LastSyncedUtc = now;
            }

            // Only running jobs are fetched for now, so a stored "Running" job that is no longer returned has
            // finished (or stopped). Its final status is not synced yet, so mark it Unknown instead of leaving a
            // phantom running job. Skipped for environments that could not be read this time.
            var fetchedKeys = todays.Select(j => (j.Environment, j.Application, j.Id)).ToHashSet();
            var reachable = snapshot.Environments.Where(e => e.Reachable).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, row) in existing)
            {
                if (syncOptions.Value.RunningOnly && row.Status == JobStatus.Running && !fetchedKeys.Contains(key) && reachable.Contains(row.Environment))
                {
                    row.Status = JobStatus.Unknown;
                    row.RawStatusText = "No longer running (final status not synced yet)";
                    row.LastSyncedUtc = now;
                }
            }

            await db.SaveChangesAsync(ct);
            logger.LogInformation("EPM sync done: fetched {Fetched}, inserted {Inserted}, updated {Updated}",
                todays.Count, inserted, updated);

            return new SyncResult(todayStart, todays.Count, inserted, updated, snapshot.Environments);
        }
        finally
        {
            _gate.Release();
        }
    }
}
