using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Epm;

public interface IEpmClient
{
    /// <summary>Fetches jobs from every configured environment. A failing environment must not fail the call.</summary>
    Task<JobsSnapshot> GetJobsAsync(CancellationToken cancellationToken);

    /// <summary>Fetches user login/logout events from every environment for the last <paramref name="hours"/> hours. A failing environment must not fail the call.</summary>
    Task<UserActivitySnapshot> GetUserActivityAsync(int hours, CancellationToken cancellationToken);
}
