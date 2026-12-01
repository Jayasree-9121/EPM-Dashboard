using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Contracts;

/// <summary>Time-boxed in-memory copy of all EPM jobs, queried with server-side paging/filtering.</summary>
public interface IJobCache
{
    Task<PagedResult<JobModel>> QueryAsync(JobQuery query, CancellationToken ct = default);
    Task<JobSummary> SummarizeAsync(string? application, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetApplicationsAsync(CancellationToken ct = default);
    CacheInfo GetInfo();
    /// <summary>Starts a background reload from EPM; current data stays available meanwhile.</summary>
    Task RefreshAsync(CancellationToken ct = default);
    /// <summary>Starts the initial background load (used at startup).</summary>
    Task WarmAsync(CancellationToken ct = default);
}
