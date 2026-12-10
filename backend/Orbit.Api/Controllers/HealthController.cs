using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orbit.Api.Data;
using SamSyncOrbit.SharedData;

namespace Orbit.Api.Controllers;

[ApiController]
[AllowAnonymous]
public sealed class HealthController(IServiceProvider services, IOrbitStateStore store, IOrbitReadModel read) : ControllerBase
{
    /// <summary>Liveness for Container Apps probes: no database call.</summary>
    [HttpGet("/health")]
    public IActionResult Live() => Ok(new { status = "ok", service = "orbit-api" });

    /// <summary>Service metadata and database reachability (no data, no secrets).</summary>
    [HttpGet("/api/health")]
    public async Task<IActionResult> Health(CancellationToken ct)
    {
        string database;
        var db = services.GetService<PlatformDbContext>();
        if (db is null) database = "not-configured";
        else
        {
            try { database = await db.Database.CanConnectAsync(ct) ? "ok" : "unreachable"; }
            catch (Exception) { database = "unreachable"; }
        }

        return Ok(new
        {
            status = database is "ok" or "not-configured" ? "ok" : "degraded",
            service = "orbit-api",
            version = typeof(HealthController).Assembly.GetName().Version?.ToString(),
            mode = store.Mode,
            database,
            connectors = read.SourceName,
            sampleDataCapturedAt = read.CapturedAt,
        });
    }
}
