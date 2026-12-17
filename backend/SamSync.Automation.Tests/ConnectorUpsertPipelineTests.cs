using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

public sealed class ConnectorUpsertPipelineTests
{
    private static PlatformDbContext CreateInMemoryDb()
    {
        var opts = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"upsert-pipeline-{Guid.NewGuid():N}")
            .Options;
        return new PlatformDbContext(opts);
    }

    [Fact]
    public async Task UpsertAndProject_IsIdempotentOnUnchangedSha256_AndReprojectsOnChange()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "ServiceNow",
            ConnectionName = "SN Prod",
            AuthMode = "OAuthClientCredentials"
        };
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();

        var recordsV1 = new List<ConnectorPolledRecord>
        {
            new(
                ExternalId: "sn-acct-1",
                PayloadJson: """{"sys_id":"sn-acct-1","number":"ACCT001","name":"Acme Corp","u_account_manager":"Alice"}""",
                SourceUpdatedAt: DateTimeOffset.UtcNow)
        };

        var first = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", recordsV1);
        Assert.Equal(1, first.InsertedCount);
        Assert.Equal(0, first.UpdatedCount);
        Assert.Equal(0, first.UnchangedCount);
        Assert.Equal(1, first.CanonicalProjectedCount);

        var auditCountAfterFirst = await db.AuditLogs.CountAsync();
        Assert.True(auditCountAfterFirst >= 3); // connector_records + accounts + account_identifiers
        Assert.All(await db.AuditLogs.ToListAsync(), a => Assert.Equal("automation", a.SourceApp));

        // Second poll with identical payload -> skipped canonical projection & zero new audit logs
        var second = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", recordsV1);
        Assert.Equal(0, second.InsertedCount);
        Assert.Equal(0, second.UpdatedCount);
        Assert.Equal(1, second.UnchangedCount);
        Assert.Equal(0, second.CanonicalProjectedCount);
        Assert.Equal(auditCountAfterFirst, await db.AuditLogs.CountAsync());

        // Third poll with changed payload -> updates staging + canonical account
        var recordsV2 = new List<ConnectorPolledRecord>
        {
            new(
                ExternalId: "sn-acct-1",
                PayloadJson: """{"sys_id":"sn-acct-1","number":"ACCT001","name":"Acme Corporation","u_account_manager":"Bob"}""",
                SourceUpdatedAt: DateTimeOffset.UtcNow)
        };

        var third = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", recordsV2);
        Assert.Equal(0, third.InsertedCount);
        Assert.Equal(1, third.UpdatedCount);
        Assert.Equal(1, third.CanonicalProjectedCount);

        var acct = await db.Accounts.SingleAsync();
        Assert.Equal("Acme Corporation", acct.Name);
        Assert.Equal("Bob", acct.AccountManager);
    }

    // ServiceNow is polled with sysparm_display_value=all, so every field arrives as {"value","display_value"}
    [Fact]
    public async Task UpsertAndProject_ServiceNowCase_WithDisplayValues_MapsLabelsAndNeverTakesOverAnotherCase()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };
        db.PlatformConnections.Add(conn);
        // A demo case that happens to carry the same case number as the incoming ServiceNow case
        var demoCase = new SharedCase { Id = Guid.NewGuid(), CaseSource = "ServiceNow", CaseNumber = "CS0091201", ServicenowCaseId = "sn-case-001", ShortDescription = "Demo case", State = "Open" };
        db.Cases.Add(demoCase);
        await db.SaveChangesAsync();

        await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts",
        [
            new("acc-sys-1", """{"sys_id":{"value":"acc-sys-1","display_value":"acc-sys-1"},"number":{"value":"ACCT0000001","display_value":"ACCT0000001"},"name":{"value":"Test Co","display_value":"Test Co"}}""", DateTimeOffset.UtcNow)
        ]);
        await db.SaveChangesAsync();

        var summary = await pipeline.UpsertAndProjectAsync(db, conn, null, "cases",
        [
            new("case-sys-9", """
                {"sys_id":{"value":"case-sys-9","display_value":"case-sys-9"},
                 "number":{"value":"CS0091201","display_value":"CS0091201"},
                 "account":{"value":"acc-sys-1","display_value":"Test Co"},
                 "state":{"value":"18","display_value":"Awaiting Info"},
                 "priority":{"value":"2","display_value":"2 - High"},
                 "active":{"value":"false","display_value":"false"},
                 "assignment_group":{"value":"grp-sys-1","display_value":"Asset Intelligence: SAM Technical"},
                 "short_description":{"value":"Agents not reporting","display_value":"Agents not reporting"},
                 "opened_at":{"value":"2026-12-10 09:00:00","display_value":"10/12/2026 09:00:00"}}
                """, DateTimeOffset.UtcNow)
        ]);
        await db.SaveChangesAsync();

        Assert.Equal(0, summary.UnmappedAccountCount);
        var imported = await db.Cases.SingleAsync(c => c.ServicenowCaseId == "case-sys-9");
        Assert.NotEqual(demoCase.Id, imported.Id);
        Assert.Equal("Awaiting Customer", imported.State);
        Assert.Equal("P2", imported.Priority);
        Assert.False(imported.IsActive);
        Assert.Equal("Asset Intelligence: SAM Technical", imported.AssignmentGroup);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero), imported.OpenedAt);
        Assert.NotNull(imported.AccountId);

        var demoAfter = await db.Cases.SingleAsync(c => c.Id == demoCase.Id);
        Assert.Equal("Demo case", demoAfter.ShortDescription);
        Assert.Equal("sn-case-001", demoAfter.ServicenowCaseId);
    }

    [Fact]
    public async Task UpsertAndProject_KeepsStagedRecordWithNullAccountId_WhenAccountCannotResolve()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var connSn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "ServiceNow",
            ConnectionName = "SN Shared",
            AuthMode = "BearerToken",
            AccountId = null
        };
        var connAtlas = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "SnowAtlas",
            ConnectionName = "Atlas Shared",
            AuthMode = "OAuthClientCredentials",
            AccountId = null
        };
        db.PlatformConnections.AddRange(connSn, connAtlas);
        await db.SaveChangesAsync();

        var snContacts = await pipeline.UpsertAndProjectAsync(db, connSn, null, "contacts",
        [
            new("sn-c-1", """{"sys_id":"sn-c-1","name":"Jane Doe","email":"jane@example.com","account":"unknown-acct"}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, snContacts.InsertedCount);
        Assert.Equal(0, snContacts.CanonicalProjectedCount);
        Assert.Equal(1, snContacts.UnmappedAccountCount);

        var atlasSummary = await pipeline.UpsertAndProjectAsync(db, connAtlas, null, "devices_summary",
        [
            new("unmapped-tenant", """{"tenantId":"unmapped-tenant","totalDevices":50,"staleDevices":5}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, atlasSummary.UnmappedAccountCount);
        Assert.Equal(0, atlasSummary.CanonicalProjectedCount);

        var atlasUsers = await pipeline.UpsertAndProjectAsync(db, connAtlas, null, "users",
        [
            new("u-1", """{"id":"u-1","email":"u@example.com","role":"Administrator","tenantId":"unmapped-tenant"}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, atlasUsers.UnmappedAccountCount);

        Assert.Empty(db.Contacts);
        Assert.Empty(db.OrbitPlatformChecks);
        Assert.Empty(db.OrbitAccountMetricsDaily);
        Assert.Empty(db.OrbitSignals);

        var staged = await db.ConnectorRecords.ToListAsync();
        Assert.Equal(3, staged.Count);
        Assert.All(staged, r =>
        {
            Assert.Null(r.AccountId);
            Assert.Null(r.CanonicalEntityId);
        });
    }

    [Fact]
    public async Task UpsertAndProject_SnowAtlasUsers_MapsPermissionAllowlistSafely_PreservingRawRole()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Mapped Acct", IsActive = true });
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            PlatformType = "SnowAtlas",
            ConnectionName = "Atlas",
            AuthMode = "OAuthClientCredentials"
        };
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();

        var summary = await pipeline.UpsertAndProjectAsync(db, conn, null, "users",
        [
            new("u-valid", """{"id":"u-valid","email":"valid@example.com","fullName":"Valid Admin","username":"vadmin","role":"administrator"}""", DateTimeOffset.UtcNow),
            new("u-custom", """{"id":"u-custom","email":"custom@example.com","fullName":"Custom Role","username":"cuser","role":"SAM Super Ninja"}""", DateTimeOffset.UtcNow)
        ]);

        Assert.Equal(2, summary.InsertedCount);
        Assert.Equal(2, summary.CanonicalProjectedCount);

        var valid = await db.Contacts.FirstAsync(c => c.SnowPortalUsername == "vadmin");
        Assert.Equal("Administrator", valid.AccountPermission);
        Assert.Equal("administrator", valid.JobRole);

        var custom = await db.Contacts.FirstAsync(c => c.SnowPortalUsername == "cuser");
        Assert.Null(custom.AccountPermission);
        Assert.Equal("SAM Super Ninja", custom.JobRole);
    }

    [Fact]
    public async Task UpsertAndProject_FlexeraOneAndMicrosoftGraph_RespectSchemaConstraintsAndGdprRule()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Flexera Acct", IsActive = true });
        var flexeraConn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            PlatformType = "FlexeraOne",
            ConnectionName = "Flexera Prod",
            AuthMode = "OAuthClientCredentials"
        };
        var graphConn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            PlatformType = "MicrosoftGraph",
            ConnectionName = "Graph Live",
            AuthMode = "ManagedIdentity"
        };
        db.PlatformConnections.AddRange(flexeraConn, graphConn);
        await db.SaveChangesAsync();

        var flexeraRes = await pipeline.UpsertAndProjectAsync(db, flexeraConn, null, "inventory_summary",
        [
            new("org-42", """{"orgId":"org-42","orgName":"Flexera Org 42","deviceCount":300,"activeCount":280,"summary":{"windows":200}}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, flexeraRes.CanonicalProjectedCount);
        Assert.Empty(db.OrbitPlatformChecks); // ck_platform_checks_source excludes FlexeraOne
        var metric = await db.OrbitAccountMetricsDaily.SingleAsync();
        Assert.Equal("FlexeraOne", metric.SourcePlatform);
        Assert.Equal(300, metric.TotalDeviceCount);
        Assert.Equal(280, metric.ActiveDeviceCount);

        var graphRes = await pipeline.UpsertAndProjectAsync(db, graphConn, null, "users_presence",
        [
            new("user-1", """{"id":"user-1","displayName":"No Persist","mail":"np@example.com"}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(0, graphRes.InsertedCount);
        Assert.DoesNotContain(await db.ConnectorRecords.ToListAsync(), r => r.PlatformType == "MicrosoftGraph");
    }

    [Fact]
    public async Task UpsertAndProject_SnowSlmAndAternity_ProjectMasterServersChecksMetricsAndSignals()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "SLM Acct", SoftcatAcctCode = "SOFT-100", IsActive = true });

        var slmConn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            PlatformType = "SnowSLM",
            ConnectionName = "SLM SPE",
            TenantOrSiteKey = "SPE-UK-01",
            AuthMode = "BasicApiKey"
        };
        var aternityConn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = null, // test resolution via SoftcatAcctCode
            PlatformType = "Aternity",
            ConnectionName = "Aternity EU",
            AuthMode = "OAuthClientCredentials"
        };
        db.PlatformConnections.AddRange(slmConn, aternityConn);
        await db.SaveChangesAsync();

        var slmCust = await pipeline.UpsertAndProjectAsync(db, slmConn, null, "customers",
        [
            new("cust-1", """{"customerId":"cust-1","customerName":"SLM Acct","serverName":"SLM-MASTER-01","appVersion":"9.42.0"}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, slmCust.CanonicalProjectedCount);

        var server = await db.MasterServers.SingleAsync();
        Assert.Equal("SLM-MASTER-01", server.ServerName);
        Assert.Equal("9.42.0", server.AppVersion);
        Assert.Equal(accountId, server.AccountId);

        var slmHealth = await pipeline.UpsertAndProjectAsync(db, slmConn, null, "health_metrics",
        [
            new("cust-1", """{"customerId":"cust-1","totalDevices":500,"activeDevices":470,"staleDevices":30,"quarantineCount":2,"dujStatus":"Healthy"}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, slmHealth.CanonicalProjectedCount);

        var aternityRes = await pipeline.UpsertAndProjectAsync(db, aternityConn, null, "device_health",
        [
            new("SOFT-100", """{"accountCode":"SOFT-100","totalDevices":250,"activeDevices":240,"staleDevices":10,"techHealthScore":88.5,"signals":[{"signalKey":"boot_slow","severity":"Red","title":"Slow Boot Times","recommendedAction":"Inspect startup apps"}]}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, aternityRes.CanonicalProjectedCount);

        Assert.Equal(2, await db.OrbitPlatformChecks.CountAsync());
        Assert.Equal(2, await db.OrbitAccountMetricsDaily.CountAsync());
        var signal = await db.OrbitSignals.SingleAsync();
        Assert.Equal(accountId, signal.AccountId);
        Assert.Equal("Red", signal.Severity);
        Assert.Equal("boot_slow", signal.SignalKey);
    }
}
