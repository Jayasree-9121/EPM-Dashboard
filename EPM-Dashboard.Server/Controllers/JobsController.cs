using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace EPM_Dashboard.Server.Controllers;

[ApiController]
[Route("api")]
public class JobsController(JobsService jobs) : ControllerBase
{
    [HttpGet("jobs")]
    public async Task<ActionResult<IReadOnlyList<Job>>> GetJobs(CancellationToken ct)
    {
        var result = await jobs.GetAllJobsAsync(ct);
        return Ok(result);
    }

    [HttpGet("summary")]
    public async Task<ActionResult<Summary>> GetSummary(
        [FromQuery] string? environment,
        [FromQuery] string? application,
        [FromQuery] int hours = 24,
        CancellationToken ct = default)
    {
        var result = await jobs.SummarizeAsync(new JobQuery(environment, application, null, hours), ct);
        return Ok(result);
    }

    [HttpGet("environments")]
    public async Task<ActionResult<IReadOnlyList<EnvironmentStatus>>> GetEnvironments(CancellationToken ct)
    {
        var snapshot = await jobs.GetSnapshotAsync(ct);
        return Ok(snapshot.Environments);
    }
}
