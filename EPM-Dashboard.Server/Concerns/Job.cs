using System.Text.Json.Serialization;

namespace EPM_Dashboard.Server.Domain;

public enum JobStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Unknown
}

public sealed record Job(
    string Id,
    string Environment,
    string Application,
    string Name,
    string Type,
    JobStatus Status,
    int? RawStatusCode,
    string? RawStatusText,
    DateTimeOffset? StartTime,
    DateTimeOffset? EndTime,
    string? User,
    string? Details,
    [property: JsonIgnore] string? DefinitionJson = null, // raw job-definition JSON; stored in SQL, not sent to the UI
    [property: JsonIgnore] string? StatusJson = null)     // raw job-console CSV row as JSON; stored in SQL, not sent to the UI
{
    public double? DurationSeconds =>
        StartTime is null ? null : ((EndTime ?? DateTimeOffset.UtcNow) - StartTime.Value).TotalSeconds;
}

public class Environment
{
    public string  Name { get; set; }
    public string URL { get; set; }
    public int Id { get; set; }
}
public sealed record EnvironmentStatus(
    string Name,
    bool Reachable,
    string? Error,
    DateTimeOffset LastRefreshedUtc,
    int JobCount);

public sealed record JobsSnapshot(
    IReadOnlyList<Job> Jobs,
    IReadOnlyList<EnvironmentStatus> Environments);

public sealed record StatusCount(JobStatus Status, int Count);

public sealed record Summary(
    int Total,
    IReadOnlyList<StatusCount> ByStatus,
    int HoursWindow,
    DateTimeOffset GeneratedUtc);
