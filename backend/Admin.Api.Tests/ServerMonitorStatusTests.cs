using System.Text.Json;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Server monitor status: only the listed fields, and ok / late / never. Non-Admins get 403: AdminApiTests.</summary>
public sealed class ServerMonitorStatusTests
{
    [Fact]
    public async Task Lists_live_servers_with_only_the_listed_fields_and_their_status()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"server-monitor-{Guid.NewGuid():N}").Options);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var now = DateTimeOffset.UtcNow;
        db.Accounts.Add(account);
        db.MasterServers.AddRange(
            new SamMasterServer { Id = Guid.NewGuid(), ServerName = "a-ok", AccountId = account.Id, LastTelemetryAt = now.AddMinutes(-29) },
            new SamMasterServer { Id = Guid.NewGuid(), ServerName = "b-late", LastTelemetryAt = now.AddMinutes(-31) },
            new SamMasterServer { Id = Guid.NewGuid(), ServerName = "c-never" },
            new SamMasterServer { Id = Guid.NewGuid(), ServerName = "d-archived", ArchivedAt = now });
        await db.SaveChangesAsync();
        var api = new ServerMonitorController(new ServiceCollection().AddSingleton(db).BuildServiceProvider());

        var body = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.Status(default)).Value, JsonSerializerOptions.Web);
        var servers = body.GetProperty("servers").EnumerateArray().ToList();

        Assert.Equal(["a-ok", "b-late", "c-never"], servers.Select(s => s.GetProperty("serverName").GetString()));
        Assert.Equal(["ok", "late", "never"], servers.Select(s => s.GetProperty("status").GetString()));
        Assert.Equal("Contoso", servers[0].GetProperty("accountName").GetString());
        Assert.Equal(["serverName", "purpose", "accountName", "lastHeartbeat", "status"], servers[0].EnumerateObject().Select(p => p.Name));
    }
}
