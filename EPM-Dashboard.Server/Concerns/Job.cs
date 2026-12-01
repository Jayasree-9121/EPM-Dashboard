namespace EPM_Dashboard.Server.Domain;

/// <summary>
/// A job definition from EPM combined with the status of its latest known run.
/// Status fields are null when the job has no known run.
/// </summary>
public class JobModel
{
    public string Application { get; set; } = string.Empty;

    // From jobdefinitions
    public string JobName { get; set; } = string.Empty;
    public string JobType { get; set; } = string.Empty;

    // From jobs history
    public int? JobId { get; set; }
    public int? Status { get; set; }
    public string? DescriptiveStatus { get; set; }
    public string? Details { get; set; }
    public List<Link> Links { get; set; } = [];

    /// <summary>Normalised status (Queued/Running/Succeeded/Failed/Cancelled/Unknown), derived from the EPM code.</summary>
    public string State => EpmStatusMapper.Map(Status, DescriptiveStatus);
}

/// <summary>EPM list envelope. <see cref="HasMore"/> drives paging.</summary>
public class JobDefinition<T>
{
    public List<T> Items { get; set; } = [];
    public List<Link> Links { get; set; } = [];
    public bool HasMore { get; set; }
    public int? Count { get; set; }
    public int? Offset { get; set; }
    public int? Limit { get; set; }
}

public class EpmApplication
{
    public string Name { get; set; } = string.Empty;
}

public class Link
{
    public string Relation { get; set; } = string.Empty;
    public string Href { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
}

public static class EpmStatusMapper
{
    public static string Map(int? code, string? text)
    {
        switch (code)
        {
            case -1:
            case 2: return "Running";
            case 0: return "Succeeded";
            case 1:
            case 4: return "Failed";
            case 3: return "Cancelled";
        }
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0) return "Unknown";
        if (t.Contains("process") || t.Contains("running") || t.Contains("progress")) return "Running";
        if (t.Contains("complet") || t.Contains("success")) return "Succeeded";
        if (t.Contains("cancel")) return "Cancelled";
        if (t.Contains("error") || t.Contains("fail")) return "Failed";
        if (t.Contains("queue") || t.Contains("pending") || t.Contains("wait")) return "Queued";
        return "Unknown";
    }
}

public record JobQuery(string? Application, string? Status, string? Search, int Page = 1, int PageSize = 25);

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total, int TotalPages);

public record StatusCount(string Status, int Count);

public record JobSummary(int Total, IReadOnlyList<StatusCount> ByStatus);

public record CacheInfo(bool Loaded, DateTime? LoadedUtc, DateTime? ExpiresUtc, int JobCount, int ApplicationCount,
    IReadOnlyDictionary<string, string> Errors, bool Loading = false, string? LoadError = null);
