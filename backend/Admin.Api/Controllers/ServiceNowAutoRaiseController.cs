using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>
/// Automatic raising (db/069): whether ORBIT may add ServiceNow requests by itself, and its limits, per ServiceNow connection.
/// Off until an admin switches it on. It only decides what goes on the "not sent" list: nothing here sends to ServiceNow.
/// </summary>
[ApiController]
[Route("api/connections/{id:guid}/auto-raise")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
[LiveDataOnly]
public sealed class ServiceNowAutoRaiseController(IServiceProvider services) : ConnectionsControllerBase
{
    // KEEP IN STEP: the checks in db/069
    private const int MostReadings = 10, MostPerCustomer = 10, MostPerDay = 50;

    public sealed record Choices(
        bool AllCustomers, Guid[]? AccountIds, bool IncludeAmber, string[]? Kinds,
        int ReadingsBeforeRaising, int MaxPerCustomerPerDay, int MaxPerDay);

    [HttpGet]
    public Task<IActionResult> Get(Guid id, CancellationToken ct) => Run(id, null, (_, _, _) => null, ct);

    /// <summary>Saves the choices. Never switches it on or off.</summary>
    [HttpPut]
    public async Task<IActionResult> Save(Guid id, [FromBody] Choices c, CancellationToken ct)
    {
        var kinds = (c.Kinds ?? []).Distinct().ToArray();
        var accounts = c.AllCustomers ? [] : (c.AccountIds ?? []).Distinct().ToArray();
        if (kinds.Length == 0) return BadRequest(new { error = "Choose at least one kind of problem." });
        if (kinds.Except(ServiceNowAutoRaise.AllKinds).Any()) return BadRequest(new { error = "That kind of problem isn't one ORBIT finds." });
        if (!c.AllCustomers && accounts.Length == 0) return BadRequest(new { error = "Choose at least one customer, or all of them." });
        if (OutOfRange(c.ReadingsBeforeRaising, MostReadings)) return BadRequest(new { error = $"Readings in a row must be 1 to {MostReadings}." });
        if (OutOfRange(c.MaxPerCustomerPerDay, MostPerCustomer)) return BadRequest(new { error = $"The most for one customer in a day must be 1 to {MostPerCustomer}." });
        if (OutOfRange(c.MaxPerDay, MostPerDay)) return BadRequest(new { error = $"The most in a day must be 1 to {MostPerDay}." });
        if (await CountCustomers(accounts, ct) != accounts.Length) return BadRequest(new { error = "One of the chosen customers is no longer in the list. Refresh and choose again." });

        return await Run(id, "ServiceNowAutoRaiseChanged", (row, _, now) =>
        {
            // Covering more while it's on starts it again from now, or the old problems it now covers would all be raised at once
            var more = (c.IncludeAmber && !row.IncludeAmber) || kinds.Except(row.Kinds).Any()
                       || (!row.AllCustomers && (c.AllCustomers || accounts.Except(row.AccountIds).Any()));
            if (row.IsOn && more) (row.SwitchedOnAt, row.SwitchedOnByUserId) = (now, CurrentAdminId());
            row.AllCustomers = c.AllCustomers;
            row.AccountIds = accounts;
            row.IncludeAmber = c.IncludeAmber;
            row.Kinds = kinds;
            row.ReadingsBeforeRaising = c.ReadingsBeforeRaising;
            row.MaxPerCustomerPerDay = c.MaxPerCustomerPerDay;
            row.MaxPerDay = c.MaxPerDay;
            return null;
        }, ct);
    }

    [HttpPost("on")]
    public Task<IActionResult> SwitchOn(Guid id, CancellationToken ct) => Run(id, "ServiceNowAutoRaiseSwitchedOn", (row, connection, now) =>
    {
        if (!connection.IsEnabled) return "This connection is switched off, so ORBIT can't tell which cases are still open. Switch it on first.";
        // Already on: keep the date, or problems found since then would stop counting as new
        if (!row.IsOn) (row.IsOn, row.SwitchedOnAt, row.SwitchedOnByUserId) = (true, now, CurrentAdminId());
        return null;
    }, ct);

    /// <summary>Stops it at once. Takes no choices and has nothing to check, so it can't be refused.</summary>
    [HttpPost("off")]
    public Task<IActionResult> SwitchOff(Guid id, CancellationToken ct) => Run(id, "ServiceNowAutoRaiseSwitchedOff", (row, _, _) =>
    {
        row.IsOn = false;
        return null;
    }, ct);

    private static bool OutOfRange(int value, int most) => value < 1 || value > most;

    // Finds the connection and its row (or the defaults), makes the change, and saves and audits it if anything is different.
    // The change says what's wrong instead, before touching the row
    private async Task<IActionResult> Run(Guid id, string? action, Func<ServiceNowAutoRaise, SharedPlatformConnection, DateTimeOffset, string?> change, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var db = services.GetService<SamSyncDbContext>();
        if (db is null)
        {
            var store = services.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var connection = store.Connections.FirstOrDefault(c => c.Id == id && c.ArchivedAt == null && c.PlatformType == "ServiceNow");
                if (connection is null) return NotFound(new { error = "ServiceNow connection not found." });
                var row = store.ServiceNowAutoRaise.FirstOrDefault(r => r.ConnectionId == id);
                if (Apply(row ??= new ServiceNowAutoRaise { ConnectionId = id }, connection, out var log) is { } error) return BadRequest(new { error });
                if (log is not null)
                {
                    if (!store.ServiceNowAutoRaise.Contains(row)) store.ServiceNowAutoRaise.Add(row);
                    store.AuditLogs.Insert(0, log);
                }
                return Ok(ToDto(row, store.Users.FirstOrDefault(u => u.Id == row.SwitchedOnByUserId)?.FullName));
            }
        }

        var conn = await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.ArchivedAt == null && c.PlatformType == "ServiceNow", ct);
        if (conn is null) return NotFound(new { error = "ServiceNow connection not found." });
        var stored = await db.ServiceNowAutoRaise.FirstOrDefaultAsync(r => r.ConnectionId == id, ct);
        var entity = stored ?? new ServiceNowAutoRaise { ConnectionId = id };
        if (Apply(entity, conn, out var entry) is { } problem) return BadRequest(new { error = problem });
        if (entry is not null)
        {
            if (stored is null) db.ServiceNowAutoRaise.Add(entity);
            db.AuditLogs.Add(entry);
            await db.SaveChangesAsync(ct);
        }
        return Ok(ToDto(entity, await db.Users.AsNoTracking().Where(u => u.Id == entity.SwitchedOnByUserId).Select(u => u.FullName).FirstOrDefaultAsync(ct)));

        string? Apply(ServiceNowAutoRaise row, SharedPlatformConnection connection, out SharedAuditLog? log)
        {
            log = null;
            var from = Shape(row);
            if (change(row, connection, now) is { } wrong) return wrong;
            var to = Shape(row);
            var (before, after) = (JsonSerializer.Serialize(from, JsonOptions), JsonSerializer.Serialize(to, JsonOptions));
            if (action is null || before == after) return null;
            row.UpdatedAt = now;
            row.UpdatedByUserId = CurrentAdminId();
            log = new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = CurrentAdminId(),
                SourceApp = "admin",
                Action = action,
                EntitySchema = "platform",
                EntityTable = "servicenow_auto_raise",
                EntityId = id,
                DiffJson = JsonSerializer.Serialize(new { displayName = connection.ConnectionName, from, to }, JsonOptions),
                OccurredAt = now,
            };
            return null;
        }
    }

    private async Task<int> CountCustomers(Guid[] accounts, CancellationToken ct)
    {
        if (services.GetService<SamSyncDbContext>() is { } db) return await db.Accounts.CountAsync(a => accounts.Contains(a.Id) && a.IsActive, ct);
        var store = services.GetRequiredService<AdminInMemoryStore>();
        lock (store.SyncRoot) return store.Accounts.Count(a => accounts.Contains(a.Id));
    }

    private static object Shape(ServiceNowAutoRaise r) => new
    {
        r.IsOn, r.SwitchedOnAt, r.AllCustomers, r.AccountIds, r.IncludeAmber, r.Kinds, r.ReadingsBeforeRaising, r.MaxPerCustomerPerDay, r.MaxPerDay,
    };

    private static object ToDto(ServiceNowAutoRaise r, string? switchedOnBy) => new
    {
        isOn = r.IsOn,
        switchedOnAt = r.SwitchedOnAt?.ToString("O"),
        switchedOnBy,
        allCustomers = r.AllCustomers,
        accountIds = r.AccountIds,
        includeAmber = r.IncludeAmber,
        kinds = r.Kinds,
        readingsBeforeRaising = r.ReadingsBeforeRaising,
        maxPerCustomerPerDay = r.MaxPerCustomerPerDay,
        maxPerDay = r.MaxPerDay,
        most = new { readings = MostReadings, perCustomer = MostPerCustomer, perDay = MostPerDay },
    };
}
