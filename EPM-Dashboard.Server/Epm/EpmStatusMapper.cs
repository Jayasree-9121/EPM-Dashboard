using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Epm;

/// <summary>
/// Maps Oracle EPM job status codes to the dashboard's own status enum.
/// Codes follow the Planning REST API job status values; verify against your pod in Phase 0.
/// </summary>
public static class EpmStatusMapper
{
    public static JobStatus Map(int? code, string? descriptiveStatus)
    {
        switch (code)
        {
            case -1: return JobStatus.Running;
            case 0: return JobStatus.Succeeded;
            case 1: return JobStatus.Failed;
            case 2: return JobStatus.Running;   // cancel pending
            case 3: return JobStatus.Cancelled;
            case 4: return JobStatus.Failed;    // invalid parameter
        }

        return MapText(descriptiveStatus);
    }

    private static JobStatus MapText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return JobStatus.Unknown;
        var t = text.Trim().ToLowerInvariant();

        if (t.Contains("process") || t.Contains("running") || t.Contains("progress")) return JobStatus.Running;
        if (t.Contains("complet") || t.Contains("success")) return JobStatus.Succeeded;
        if (t.Contains("cancel")) return JobStatus.Cancelled;
        if (t.Contains("error") || t.Contains("fail")) return JobStatus.Failed;
        if (t.Contains("queue") || t.Contains("pending") || t.Contains("wait")) return JobStatus.Queued;
        return JobStatus.Unknown;
    }
}
