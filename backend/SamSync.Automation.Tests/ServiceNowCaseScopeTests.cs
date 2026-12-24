using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class ServiceNowCaseScopeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Accounts_come_from_open_and_recent_cases_and_contacts_only_for_mapped_accounts()
    {
        var opts = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"sn-scope-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(opts);
        var conn = Guid.NewGuid();
        void Case(string id, string account, string contact, bool active, int daysAgo) => db.ConnectorRecords.Add(new SharedConnectorRecord
        {
            Id = Guid.NewGuid(), ConnectionId = conn, PlatformType = "ServiceNow", DatasetKey = "cases", ExternalId = id,
            SourceUpdatedAt = Now.AddDays(-daysAgo),
            PayloadJson = $$$"""{"sys_id":{"value":"{{{id}}}"},"account":{"value":"{{{account}}}","display_value":"x"},"contact":{"value":"{{{contact}}}"},"active":{"value":"{{{(active ? "true" : "false")}}}"}}"""
        });
        Case("c1", "acc-mapped", "con-1", active: false, daysAgo: 30);    // recent, closed
        Case("c2", "acc-pending", "con-2", active: false, daysAgo: 100);  // recent, closed, account not mapped
        Case("c3", "acc-old", "con-3", active: false, daysAgo: 800);      // closed long ago: left out
        Case("c4", "acc-open", "con-4", active: true, daysAgo: 800);      // open, however old
        Case("c5", "acc-mapped", "con-5", active: true, daysAgo: 1);
        db.ConnectorRecords.Add(new SharedConnectorRecord { Id = Guid.NewGuid(), ConnectionId = Guid.NewGuid(), PlatformType = "ServiceNow", DatasetKey = "cases", ExternalId = "other", PayloadJson = """{"account":"acc-other-connection","active":"true"}""" });
        db.AccountIdentifiers.Add(new SharedAccountIdentifier { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), IdentifierType = "servicenow_account_id", IdentifierValue = "acc-mapped", MappingStatus = "Mapped" });
        db.AccountIdentifiers.Add(new SharedAccountIdentifier { Id = Guid.NewGuid(), IdentifierType = "servicenow_account_id", IdentifierValue = "acc-pending", MappingStatus = "Pending" });
        await db.SaveChangesAsync();

        Assert.Equal(["acc-mapped", "acc-open", "acc-pending"], await ServiceNowCaseScope.SysIdsAsync(db, conn, "accounts", Now, default));
        Assert.Equal(["con-1", "con-5"], await ServiceNowCaseScope.SysIdsAsync(db, conn, "contacts", Now, default));
        Assert.Null(await ServiceNowCaseScope.SysIdsAsync(db, conn, "cases", Now, default));
    }

    // Issue #468
    [Fact]
    public async Task Origin_unread_cases_are_Unknown_ServiceNow_cases_stored_without_contact_type_open_first()
    {
        var opts = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"sn-origin-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(opts);
        var conn = Guid.NewGuid();
        await SeedOriginCasesAsync(db, conn);

        Assert.Equal(["open-old", "closed-old"], await ServiceNowCaseScope.OriginUnreadSysIdsAsync(db, conn, default));
        Assert.Empty(await ServiceNowCaseScope.OriginUnreadSysIdsAsync(db, Guid.NewGuid(), default));
    }

    /// <summary>Shared with the real-Postgres test: only open-old and closed-old should be picked.</summary>
    internal static async Task SeedOriginCasesAsync(PlatformDbContext db, Guid conn)
    {
        void Case(string id, string payload, string raisedVia = CaseOrigin.Unknown, bool active = true, string source = "ServiceNow")
        {
            db.ConnectorRecords.Add(new SharedConnectorRecord { Id = Guid.NewGuid(), ConnectionId = conn, PlatformType = "ServiceNow", DatasetKey = "cases", ExternalId = id, PayloadJson = payload });
            db.Cases.Add(new SharedCase { Id = Guid.NewGuid(), CaseNumber = "CS-" + id, CaseSource = source, ServicenowCaseId = id, RaisedVia = raisedVia, IsActive = active, State = "Open" });
        }
        Case("closed-old", """{"sys_id":"closed-old"}""", active: false);
        Case("open-old", """{"sys_id":"open-old"}""");
        Case("read-empty", """{"sys_id":"read-empty","contact_type":{"value":"","display_value":""}}""");  // read since 074: genuinely unknown
        Case("known", """{"sys_id":"known"}""", raisedVia: CaseOrigin.ServiceNowTeam);
        Case("flexera", """{"sys_id":"flexera"}""", source: "Flexera");
        await db.SaveChangesAsync();
    }

    [Fact]
    public void Filter_replaces_the_query_and_keeps_other_settings()
    {
        var json = ServiceNowCaseScope.FilterFor("""{"query":"number=ACCT0082272","table":"customer_account"}""", ["a", "b"]);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("sys_idINa,b", doc.RootElement.GetProperty("query").GetString());
        Assert.Equal("customer_account", doc.RootElement.GetProperty("table").GetString());
        Assert.Equal("""{"query":"sys_idINa"}""", ServiceNowCaseScope.FilterFor(null, ["a"]));
    }
}
