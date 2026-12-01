using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Contracts;

/// <summary>Talks to the Oracle EPM REST API.</summary>
public interface IJobProvider
{
    /// <summary>
    /// Loads job definitions + latest run status for every EPM application, fetching all lists page by page.
    /// Per-application failures are reported in <c>Errors</c> rather than failing the whole load.
    /// </summary>
    /// <param name="previous">Last snapshot; jobs still running in it are polled instead of being started again.</param>
    Task<JobLoadResult> LoadAllAsync(IReadOnlyList<JobModel>? previous = null, CancellationToken ct = default);
}

public record JobLoadResult(IReadOnlyList<JobModel> Jobs, IReadOnlyDictionary<string, string> Errors);
