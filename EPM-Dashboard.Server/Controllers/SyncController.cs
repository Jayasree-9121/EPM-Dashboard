using EPM_Dashboard.Server.Services;
using Microsoft.AspNetCore.Mvc;

namespace EPM_Dashboard.Server.Controllers;

[ApiController]
[Route("api/sync")]
public class SyncController(JobSyncService sync) : ControllerBase
{
    /// <summary>Runs a sync now: fetch today's jobs from Oracle EPM and upsert into SQL Server.</summary>
    [HttpPost]
    public async Task<ActionResult<SyncResult>> Run(CancellationToken ct) =>
        Ok(await sync.SyncTodayAsync(ct));
}
