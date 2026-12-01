using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Epm;

/// <summary>Maps the job console's "Run Status" text (Processing, Completed, Error, ...) to the dashboard's status enum.</summary>
public static class EpmStatusMapper
{
    public static JobStatus Map(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return JobStatus.Unknown;
        var t = text.Trim().ToLowerInvariant();

        if (t.Contains("process") || t.Contains("running") || t.Contains("progress")) return JobStatus.Running;
        if (t.Contains("pending cancel")) return JobStatus.Running;   // still running until the cancel lands
        if (t.Contains("cancel")) return JobStatus.Cancelled;
        if (t.Contains("error") || t.Contains("fail")) return JobStatus.Failed; // before "complet": "Completed with errors"
        if (t.Contains("complet") || t.Contains("success")) return JobStatus.Succeeded;
        if (t.Contains("queue") || t.Contains("pending") || t.Contains("wait")) return JobStatus.Queued;
        return JobStatus.Unknown;
    }
}
