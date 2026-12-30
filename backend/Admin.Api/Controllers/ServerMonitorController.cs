using Admin.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Whether the server monitors are reporting, for Connections, Server monitor. Read only; admins only.</summary>
[ApiController]
[Route("api/server-monitor")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
[LiveDataOnly]
public sealed class ServerMonitorController(IServiceProvider services) : ControllerBase
{
    public sealed record ServerStatus(string ServerName, string Purpose, string? AccountName, DateTimeOffset? LastHeartbeat, string Status);

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        // The local demo without a database has no monitored servers
        if (services.GetService<SamSyncDbContext>() is not { } db) return Ok(new { servers = Array.Empty<ServerStatus>() });
        var rows = await (
            from s in db.MasterServers.AsNoTracking()
            where s.ArchivedAt == null
            join a in db.Accounts on s.AccountId equals (Guid?)a.Id into accounts
            from a in accounts.DefaultIfEmpty()
            orderby s.ServerName
            select new { s.ServerName, s.ServerPurpose, AccountName = a == null ? null : a.Name, s.LastTelemetryAt }).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        return Ok(new
        {
            servers = rows.Select(r => new ServerStatus(r.ServerName, r.ServerPurpose, r.AccountName, r.LastTelemetryAt,
                r.LastTelemetryAt is not { } at ? "never" : now - at > SamMasterServer.LateAfter ? "late" : "ok")),
        });
    }
}
