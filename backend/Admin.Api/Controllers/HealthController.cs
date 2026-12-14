using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Admin.Api.Services;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController(
    IServiceProvider services,
    AdminAutoEngineClient autoClient,
    IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        var mode = db is null ? "demo" : "postgres";
        var dbConnected = false;

        if (db is not null)
        {
            try
            {
                dbConnected = await db.Database.CanConnectAsync(ct);
            }
            catch
            {
                dbConnected = false;
            }
        }

        return Ok(new
        {
            status = db is null || dbConnected ? "Healthy" : "Degraded",
            service = "Admin.Api",
            mode,
            databaseConnected = db is null ? (bool?)null : dbConnected,
            autoEngineConfigured = autoClient.IsConfigured,
            notifyEngineConfigured = !string.IsNullOrWhiteSpace(configuration["NOTIFY_ENGINE_URL"]),
            samsyncSiteUrl = NormalizeUrl(configuration["SAMSYNC_SITE_URL"]),
            orbitSiteUrl = NormalizeUrl(configuration["ORBIT_SITE_URL"]),
            visualWorkflowUrl = NormalizeUrl(configuration["VISUAL_WORKFLOW_URL"]),
            timestamp = DateTimeOffset.UtcNow,
        });
    }

    private static string? NormalizeUrl(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? null : raw.Trim().TrimEnd('/');
}
