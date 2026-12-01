using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Data;

/// <summary>
/// One row per EPM job: the job definition (name, type, user) and its status/timing live together.
/// Natural key = Environment + Application + JobId; re-syncing a job updates the same row.
/// </summary>
public class JobRecord
{
    public long Id { get; set; }

    // Identity of the job in Oracle
    public string Environment { get; set; } = "";
    public string Application { get; set; } = "";
    public string JobId { get; set; } = "";

    // Job definition
    public string JobName { get; set; } = "";
    public string JobType { get; set; } = "";
    public string? UserName { get; set; }

    /// <summary>Full JSON of the matching entry from the jobdefinitions API (null if no definition matched).</summary>
    public string? DefinitionJson { get; set; }

    // Job status
    public JobStatus Status { get; set; }
    public int? RawStatusCode { get; set; }
    public string? RawStatusText { get; set; }

    /// <summary>The job-console CSV row for this job, as JSON (every column Oracle sent).</summary>
    public string? StatusJson { get; set; }
    public DateTimeOffset? StartTime { get; set; }
    public DateTimeOffset? EndTime { get; set; }
    public string? Details { get; set; }

    // Bookkeeping
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSyncedUtc { get; set; }
}
