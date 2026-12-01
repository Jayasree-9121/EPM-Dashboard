using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Providers;
using Microsoft.AspNetCore.Mvc;

namespace EPM_Dashboard.Server.Controllers;

[ApiController]
[Route("api")]
public class JobController(IJobCache cache, ILogger<JobController> logger) : ControllerBase
{
    /// <summary>One page of jobs. Filters: application, status, search (job name/type).</summary>
    [HttpGet("jobs")]
    public Task<ActionResult<PagedResult<JobModel>>> GetJobs(
        [FromQuery] string? application, [FromQuery] string? status, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
        => Guard(() => cache.QueryAsync(new JobQuery(application, status, search, page, pageSize), ct));

    [HttpGet("jobs/summary")]
    public Task<ActionResult<JobSummary>> GetSummary([FromQuery] string? application, CancellationToken ct)
        => Guard(() => cache.SummarizeAsync(application, ct));

    [HttpGet("applications")]
    public Task<ActionResult<IReadOnlyList<string>>> GetApplications(CancellationToken ct)
        => Guard(() => cache.GetApplicationsAsync(ct));

    [HttpGet("cache")]
    public ActionResult<CacheInfo> GetCache() => cache.GetInfo();

    /// <summary>Start a reload from EPM now (otherwise the cache refreshes itself after Epm:CacheHours).</summary>
    [HttpPost("cache/refresh")]
    public async Task<ActionResult<CacheInfo>> Refresh(CancellationToken ct)
    {
        await cache.RefreshAsync(ct); // starts a background reload; existing data keeps being served
        return Accepted(cache.GetInfo());
    }

    private async Task<ActionResult<T>> Guard<T>(Func<Task<T>> action)
    {
        try { return Ok(await action()); }
        catch (OperationCanceledException) { throw; }
        catch (JobsLoadingException ex)
        {
            // 503 + Retry-After: the first load from EPM is still running; the UI polls until it is ready.
            Response.Headers.RetryAfter = "5";
            return Problem(title: "Loading", detail: ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "EPM request failed");
            return Problem(title: "Could not load jobs from Oracle EPM", detail: ex.Message, statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
