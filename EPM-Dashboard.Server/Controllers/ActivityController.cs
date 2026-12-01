using EPM_Dashboard.Server.Domain;
using EPM_Dashboard.Server.Epm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace EPM_Dashboard.Server.Controllers;

[ApiController]
[Route("api")]
public class ActivityController(IEpmClient epm, IMemoryCache cache) : ControllerBase
{
    /// <summary>Login/logout events from every environment. Cached briefly so browser refreshes don't hammer the pods.</summary>
    [HttpGet("activity")]
    public async Task<ActionResult<UserActivitySnapshot>> GetActivity([FromQuery] int hours = 24, CancellationToken ct = default)
    {
        hours = Math.Clamp(hours, 1, 24 * 120);
        var snapshot = await cache.GetOrCreateAsync($"activity:{hours}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            return await epm.GetUserActivityAsync(hours, ct);
        });
        return Ok(snapshot);
    }
}
