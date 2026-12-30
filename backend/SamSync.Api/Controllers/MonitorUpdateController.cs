using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Controllers;

/// <summary>
/// Updates and settings for a server's monitor (issue #755). Only the monitor's own sign-in, bound to one server (db/158),
/// and only for that server: the server id comes from the sign-in, never from the request.
/// </summary>
[ApiController]
[Route("api/servers/monitor-update")]
[Authorize(Policy = AuthorizationPolicies.ServersHeartbeat)]
[AlwaysLiveData]
public sealed class MonitorUpdateController(MonitorUpdates updates, IMonitorReleaseStore store) : ControllerBase
{
    private Guid? BoundServer => Guid.TryParse(User.FindFirstValue(ApiClientAuthService.ServerIdClaim), out var id) ? id : null;

    private ObjectResult NotAMonitor() =>
        StatusCode(StatusCodes.Status403Forbidden, new { error = "Only a server monitor's own sign-in can ask for updates." });

    [HttpGet]
    public async Task<IActionResult> Check([FromQuery] string? version, [FromQuery] int settingsRevision, CancellationToken ct)
    {
        if (BoundServer is not { } server) return NotAMonitor();
        if (MonitorRules.ParseVersion(version) is null) return BadRequest(new { error = "version must be the installed version number." });
        return Ok(await updates.CheckAsync(server, version!, settingsRevision, ct));
    }

    /// <summary>The installer, streamed through Sync, only while that version is offered to this server.</summary>
    [HttpGet("{version}/msi")]
    public async Task<IActionResult> Msi(string version, CancellationToken ct)
    {
        if (BoundServer is not { } server) return NotAMonitor();
        if (MonitorRules.ParseVersion(version) is null || !await updates.MayDownloadAsync(server, version, ct)) return NotFound();
        var msi = await store.OpenAsync(version, ct);
        return msi is null ? NotFound() : File(msi, "application/x-msi", "SyncServiceMonitor-win-x64.msi");
    }
}
