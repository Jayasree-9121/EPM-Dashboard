using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Epm;

public interface IEpmClient
{
    /// <summary>Fetches jobs from every configured environment. A failing environment must not fail the call.</summary>
    Task<JobsSnapshot> GetJobsAsync(CancellationToken cancellationToken);
}
