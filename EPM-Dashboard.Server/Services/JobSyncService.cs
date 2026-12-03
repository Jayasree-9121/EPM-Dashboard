using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Data;
using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Epm;

namespace EPM_Dashboard.Server.Services;

public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    /// <summary>Runs the background sync. The manual POST /api/sync endpoint works either way.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>true = only jobs that are running now (phase 1). false = every job that started today, any status.</summary>
    public bool RunningOnly { get; set; } = true;

    /// <summary>How many days of job history to pull from the Oracle job console (today counts as day 1).</summary>
    public int Days { get; set; } = 30;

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
    IDataAccessProvider data,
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
            // Start of the history window: local midnight, (Days - 1) days ago.
            var todayStart = new DateTimeOffset(DateTime.Today.AddDays(-(Math.Max(1, syncOptions.Value.Days) - 1)));
            var snapshot = await client.GetJobsAsync(ct);

            foreach (var env in snapshot.Environments.Where(e => !e.Reachable))
                logger.LogWarning("EPM environment {Environment} unreachable during sync: {Error}", env.Name, env.Error);

            LastEnvironments = snapshot.Environments;

            // The console export covers the last Sync:Days days; a row whose start time could not be parsed is
            // kept, anything that started before the window is dropped.
            // De-duplicate on the natural key in case Oracle returns a job twice.
            var todays = snapshot.Jobs
                .Where(j => j.StartTime is null || j.StartTime >= todayStart)
                .GroupBy(j => (j.Environment, j.Application, j.Id))
                .Select(g => g.Last())
                .ToList();

            var reachable = snapshot.Environments.Where(e => e.Reachable)
                .Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

            // With RunningOnly, a stored "Running" job that is no longer returned has finished; it is marked
            // Unknown (only for environments that could be read this time).
            var (inserted, updated) = await UpsertAsync(todays, todayStart, reachable, syncOptions.Value.RunningOnly);

            logger.LogInformation("EPM sync done: fetched {Fetched}, inserted {Inserted}, updated {Updated}",
                todays.Count, inserted, updated);

            return new SyncResult(todayStart, todays.Count, inserted, updated, snapshot.Environments);
        }
        finally
        {
            _gate.Release();
        }
    }

    private const string UpdateSql = """
        UPDATE dbo.Job SET
            JobName = @JobName, JobType = @JobType, UserName = @UserName,
            DefinitionJson = @DefinitionJson, StatusJson = @StatusJson,
            Status = @Status, RawStatusCode = @RawStatusCode, RawStatusText = @RawStatusText,
            StartTime = @StartTime, EndTime = @EndTime, Details = @Details, LastSyncedUtc = @Now
        WHERE Environment = @Environment AND Application = @Application AND JobId = @JobId
        """;

    private const string InsertSql = """
        INSERT INTO dbo.Job
            (Environment, Application, JobId, JobName, JobType, UserName, DefinitionJson, StatusJson,
             Status, RawStatusCode, RawStatusText, StartTime, EndTime, Details, FirstSeenUtc, LastSyncedUtc)
        VALUES
            (@Environment, @Application, @JobId, @JobName, @JobType, @UserName, @DefinitionJson, @StatusJson,
             @Status, @RawStatusCode, @RawStatusText, @StartTime, @EndTime, @Details, @Now, @Now)
        """;

    private const string MarkFinishedSql = """
        UPDATE dbo.Job SET Status = 'Unknown',
            RawStatusText = 'No longer running (final status not synced yet)', LastSyncedUtc = @Now
        WHERE Id = @Id
        """;

    /// <summary>Upserts jobs on (Environment, Application, JobId) within today's window.</summary>
    private async Task<(int Inserted, int Updated)> UpsertAsync(
        IReadOnlyList<Job> jobs, DateTimeOffset todayStart,
        ISet<string> reachableEnvironments, bool runningOnly)
    {
        var now = DateTimeOffset.UtcNow;
        var existing = (await data.GetItemsAsync<JobRecord>(
                "SELECT * FROM dbo.Job WHERE StartTime IS NULL OR StartTime >= @todayStart", new { todayStart }))
            .ToDictionary(r => (r.Environment, r.Application, r.JobId));

        var toInsert = new List<object>();
        var toUpdate = new List<object>();
        foreach (var job in jobs)
        {
            var p = new
            {
                job.Environment, job.Application, JobId = job.Id,
                JobName = job.Name, JobType = job.Type, UserName = job.User,
                job.DefinitionJson, job.StatusJson,
                Status = job.Status.ToString(), job.RawStatusCode, job.RawStatusText,
                job.StartTime, job.EndTime, job.Details, Now = now
            };
            (existing.ContainsKey((job.Environment, job.Application, job.Id)) ? toUpdate : toInsert).Add(p);
        }

        // UpdateItem has no try/catch, so a failure surfaces to the caller instead of being swallowed.
        if (toUpdate.Count > 0) data.UpdateItem(UpdateSql, toUpdate);
        if (toInsert.Count > 0) data.UpdateItem(InsertSql, toInsert);

        if (runningOnly)
        {
            // A stored "Running" job that is no longer returned has finished (or stopped); its final status is
            // not synced yet, so mark it Unknown instead of leaving a phantom running job.
            var fetchedKeys = jobs.Select(j => (j.Environment, j.Application, j.Id)).ToHashSet();
            var finished = existing
                .Where(kv => kv.Value.Status == JobStatus.Running && !fetchedKeys.Contains(kv.Key) &&
                             reachableEnvironments.Contains(kv.Value.Environment))
                .Select(kv => (object)new { kv.Value.Id, Now = now })
                .ToList();
            if (finished.Count > 0) data.UpdateItem(MarkFinishedSql, finished);
        }

        return (toInsert.Count, toUpdate.Count);
    }
}
