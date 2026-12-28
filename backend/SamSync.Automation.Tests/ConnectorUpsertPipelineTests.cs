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
    public async Task UpsertAndProject_ServiceNowAccount_WaitsForMapping_ThenLinksWithoutRenaming()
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

        // ServiceNow never creates a customer: the account waits on the mappings page.
        var first = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", recordsV1);
        Assert.Equal(1, first.InsertedCount);
        Assert.Equal(0, first.CanonicalProjectedCount);
        Assert.Equal(1, first.UnmappedAccountCount);
        Assert.Empty(await db.Accounts.ToListAsync());
        var pending = await db.AccountIdentifiers.SingleAsync();
        Assert.Equal(("servicenow_account_id", "sn-acct-1", "Acme Corp", "Pending"), (pending.IdentifierType, pending.IdentifierValue, pending.ExternalName, pending.MappingStatus));
        Assert.Null(pending.AccountId);
        Assert.All(await db.AuditLogs.ToListAsync(), a => Assert.Equal("automation", a.SourceApp));

        // A case for the unmapped account still syncs, with no customer yet
        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases",
            [new("case-1", """{"sys_id":"case-1","number":"CS001","account":"sn-acct-1","short_description":"Agents down"}""", DateTimeOffset.UtcNow)]);
        Assert.Null((await db.Cases.SingleAsync()).AccountId);

        // Unchanged and still unmapped: nothing is projected, nothing is audited
        var auditCount = await db.AuditLogs.CountAsync();
        var second = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", recordsV1);
        Assert.Equal(1, second.UnchangedCount);
        Assert.Equal(0, second.CanonicalProjectedCount);
        Assert.Equal(auditCount, await db.AuditLogs.CountAsync());

        // Someone maps it to an existing customer with its own name
        var acct = new SharedAccount { Id = Guid.NewGuid(), Name = "Acme (SAMSync)", IsActive = true };
        db.Accounts.Add(acct);
        pending.AccountId = acct.Id;
        pending.MappingStatus = "Mapped";
        await db.SaveChangesAsync();

        // The next polls link the waiting account record and its case, though ServiceNow changed neither
        var third = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts", []);
        Assert.Equal(1, third.CanonicalProjectedCount);
        Assert.Equal(acct.Id, (await db.ConnectorRecords.SingleAsync(r => r.ExternalId == "sn-acct-1")).AccountId);
        Assert.Equal("sn-acct-1", (await db.Accounts.SingleAsync()).ServicenowAccountId);
        Assert.True(await db.AccountIdentifiers.AnyAsync(i => i.IdentifierType == "servicenow_acct_number" && i.AccountId == acct.Id));
        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases", []);
        Assert.Equal(acct.Id, (await db.Cases.SingleAsync()).AccountId);

        // A later change in ServiceNow updates the account manager but never renames the customer
        var fourth = await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts",
            [new("sn-acct-1", """{"sys_id":"sn-acct-1","number":"ACCT001","name":"Acme Corporation","u_account_manager":"Bob"}""", DateTimeOffset.UtcNow)]);
        Assert.Equal(1, fourth.UpdatedCount);
        var after = await db.Accounts.SingleAsync();
        Assert.Equal("Acme (SAMSync)", after.Name);
        Assert.Equal("Bob", after.AccountManager);

        // Once it has been set by hand in SAMSync or ORBIT, ServiceNow no longer changes it
        after.AccountManager = "Carol";
        after.AccountManagerSetLocallyAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        await pipeline.UpsertAndProjectAsync(db, conn, null, "accounts",
            [new("sn-acct-1", """{"sys_id":"sn-acct-1","number":"ACCT001","name":"Acme Corporation","u_account_manager":"Dan"}""", DateTimeOffset.UtcNow.AddMinutes(1))]);
        Assert.Equal("Carol", (await db.Accounts.SingleAsync()).AccountManager);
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
        var identifier = await db.AccountIdentifiers.SingleAsync(i => i.IdentifierValue == "acc-sys-1");
        var testCo = new SharedAccount { Id = Guid.NewGuid(), Name = "Test Co", IsActive = true };
        db.Accounts.Add(testCo);
        identifier.AccountId = testCo.Id;
        identifier.MappingStatus = "Mapped";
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
                 "u_customer_ref":{"value":"PO-4471","display_value":"PO-4471"},
                 "assigned_to":{"value":"sn-usr-77","display_value":"Jim Carter"},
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
        Assert.Equal("PO-4471", imported.CustomerReference);
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero), imported.OpenedAt);
        Assert.NotNull(imported.AccountId);

        // ServiceNow's assignee is kept even with no SAMSync user, then linked once a user has their ServiceNow ID
        Assert.Equal("sn-usr-77", imported.ServicenowAssignedToId);
        Assert.Equal("Jim Carter", imported.ServicenowAssignedToName);
        Assert.Null(imported.AssignedUserId);
        var jim = new SharedUser { Id = Guid.NewGuid(), FullName = "Jamie Carter", Email = "jamie.carter@example.com", ServicenowUserId = "sn-usr-77" };
        db.Users.Add(jim);
        await db.SaveChangesAsync();
        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases", []);
        Assert.Equal(jim.Id, (await db.Cases.SingleAsync(c => c.ServicenowCaseId == "case-sys-9")).AssignedUserId);

        var demoAfter = await db.Cases.SingleAsync(c => c.Id == demoCase.Id);
        Assert.Equal("Demo case", demoAfter.ShortDescription);
        Assert.Equal("sn-case-001", demoAfter.ServicenowCaseId);
    }

    [Theory]
    [InlineData("Resolved", false)]
    [InlineData("Closed", false)]
    [InlineData("Awaiting Info", true)]
    public async Task UpsertAndProject_ResolvedOrClosedServiceNowCase_IsInactiveEvenWhenServiceNowSaysActive(string state, bool active)
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };

        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases",
            [new("case-1", $$"""{"sys_id":"case-1","state":"{{state}}","active":"true"}""", DateTimeOffset.UtcNow)]);
        await db.SaveChangesAsync();

        Assert.Equal(active, (await db.Cases.SingleAsync()).IsActive);
    }

    // Issue #439: "Raised via" for ServiceNow cases (CaseOrigin.ForServiceNow)
    [Fact]
    public async Task UpsertAndProject_ServiceNowCase_RaisedVia_FollowsTheRuleAndNeverGuesses()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "OAuthClientCredentials" };
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), FullName = "Cus Tomer", ServicenowContactId = "sn-contact-1" });
        db.OutboundSyncJobs.Add(new PlatformOutboundSyncJob { Id = Guid.NewGuid(), ConnectionId = conn.Id, SourceApp = "orbit", EntityTable = "orbit.case_requests", Operation = "Create", ExternalId = "CS-ORBIT-2", IdempotencyKey = "k", PayloadJson = "{}", Status = "Succeeded" });
        // SAMSync made this one; the sync later finds it by number and must keep SAMSync
        db.Cases.Add(new SharedCase { Id = Guid.NewGuid(), CaseSource = "Internal", CaseNumber = "CS-SAM-1", RaisedVia = CaseOrigin.SamSync, State = "Open" });
        await db.SaveChangesAsync();

        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases",
        [
            new("c-orbit", """{"sys_id":"c-orbit","number":"CS-ORBIT-1","correlation_id":"ORBIT|disk-low","opened_by":"sn-usr-9"}""", DateTimeOffset.UtcNow),
            new("c-orbit2", """{"sys_id":"c-orbit2","number":"CS-ORBIT-2","correlation_id":"samsync:x"}""", DateTimeOffset.UtcNow),
            new("c-contact", """{"sys_id":"c-contact","number":"CS-C-1","opened_by":{"value":"sn-contact-1","display_value":"Cus Tomer"},"contact_type":"phone"}""", DateTimeOffset.UtcNow),
            new("c-portal", """{"sys_id":"c-portal","number":"CS-C-2","opened_by":"sn-guest","contact_type":{"value":"web","display_value":"Web"}}""", DateTimeOffset.UtcNow),
            new("c-phone", """{"sys_id":"c-phone","number":"CS-U-1","opened_by":"sn-usr-9","contact_type":"phone"}""", DateTimeOffset.UtcNow),
            new("c-sam", """{"sys_id":"c-sam","number":"CS-SAM-1","opened_by":"sn-usr-9","contact_type":"web"}""", DateTimeOffset.UtcNow),
        ]);
        await db.SaveChangesAsync();

        async Task<string> Via(string sysId) => (await db.Cases.SingleAsync(c => c.ServicenowCaseId == sysId)).RaisedVia;
        Assert.Equal(CaseOrigin.Orbit, await Via("c-orbit"));
        Assert.Equal(CaseOrigin.Orbit, await Via("c-orbit2"));
        Assert.Equal(CaseOrigin.ServiceNowCustomer, await Via("c-contact"));
        Assert.Equal(CaseOrigin.ServiceNowCustomer, await Via("c-portal"));
        Assert.Equal(CaseOrigin.Unknown, await Via("c-phone"));
        Assert.Equal(CaseOrigin.SamSync, await Via("c-sam"));

        // The opener becomes a SAMSync user later: the next poll knows it was our team, without ServiceNow changing the case
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Our Person", Email = "our.person@example.com", ServicenowUserId = "sn-usr-9" });
        await db.SaveChangesAsync();
        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases", []);
        await db.SaveChangesAsync();
        Assert.Equal(CaseOrigin.ServiceNowTeam, await Via("c-phone"));
        Assert.Equal(CaseOrigin.Orbit, await Via("c-orbit"));
        Assert.Equal(CaseOrigin.SamSync, await Via("c-sam"));
    }

    [Fact]
    public async Task UpsertAndProject_NeverWritesServiceNowDetailsBackOverAnAnonymisedContactOrCase()
    {
        // Issue #580: anonymised under retention stays anonymised when ServiceNow sends the record again
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var accountId = Guid.NewGuid();
        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "BearerToken" };
        db.PlatformConnections.Add(conn);
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso" });
        db.AccountIdentifiers.Add(new SharedAccountIdentifier { Id = Guid.NewGuid(), AccountId = accountId, IdentifierType = "servicenow_account_id", IdentifierValue = "acct-1" });
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, FullName = Retention.RemovedContact, ServicenowContactId = "c-1", AnonymisedAt = DateTimeOffset.UtcNow });
        db.Cases.Add(new SharedCase { Id = Guid.NewGuid(), AccountId = accountId, CaseSource = "ServiceNow", ServicenowCaseId = "k-1", State = "Closed", Description = Retention.Removed, AnonymisedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        await pipeline.UpsertAndProjectAsync(db, conn, null, "contacts",
            [new("c-1", """{"sys_id":"c-1","name":"Pat Person","email":"pat@example.com","account":"acct-1"}""", DateTimeOffset.UtcNow)]);
        await pipeline.UpsertAndProjectAsync(db, conn, null, "cases",
            [new("k-1", """{"sys_id":"k-1","number":"CS1","account":"acct-1","contact":"c-1","description":"Call Pat","short_description":"Pat's laptop"}""", DateTimeOffset.UtcNow)]);
        await db.SaveChangesAsync();

        var contact = await db.Contacts.SingleAsync();
        Assert.Equal((Retention.RemovedContact, (string?)null), (contact.FullName, contact.Email));
        var kase = await db.Cases.SingleAsync();
        Assert.Equal((Retention.Removed, (string?)null, (Guid?)null), (kase.Description, kase.ShortDescription, kase.ContactId));
        Assert.DoesNotContain(await db.AuditLogs.Select(a => a.DiffJson).ToListAsync(), d => d.Contains("pat@example.com"));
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

        var atlasHealth = await pipeline.UpsertAndProjectAsync(db, connAtlas, null, "technical_health",
        [
            new("unmapped-tenant", """{"id":"unmapped-tenant","name":"unmapped-tenant","platform":"Snow Atlas","total":50,"reporting":45,"reportingDays":7,"old90":5,"errors":{}}""", DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, atlasHealth.UnmappedAccountCount);
        Assert.Equal(0, atlasHealth.CanonicalProjectedCount);

        Assert.Empty(db.Contacts);
        Assert.Empty(OrbitDbContext.On(db).PlatformChecks);
        Assert.Empty(OrbitDbContext.On(db).AccountMetricsDaily);
        Assert.Empty(OrbitDbContext.On(db).Signals);

        var staged = await db.ConnectorRecords.ToListAsync();
        Assert.Equal(2, staged.Count);
        Assert.All(staged, r =>
        {
            Assert.Null(r.AccountId);
            Assert.Null(r.CanonicalEntityId);
        });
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
        Assert.Empty(OrbitDbContext.On(db).PlatformChecks); // ck_platform_checks_source excludes FlexeraOne
        var metric = await OrbitDbContext.On(db).AccountMetricsDaily.SingleAsync();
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

        Assert.Equal(2, await OrbitDbContext.On(db).PlatformChecks.CountAsync());
        Assert.Equal(2, await OrbitDbContext.On(db).AccountMetricsDaily.CountAsync());
        Assert.All(await OrbitDbContext.On(db).AccountMetricsDaily.ToListAsync(), m => Assert.Null(m.TechHealthScore));
        var signal = await OrbitDbContext.On(db).Signals.SingleAsync();
        Assert.Equal(accountId, signal.AccountId);
        Assert.Equal("Red", signal.Severity);
        Assert.Equal("boot_slow", signal.SignalKey);
    }

    [Fact]
    public async Task UpsertAndProject_SnowSlmTechnicalHealth_StoresUnscoredReadingFillsDeviceCountAndLicences()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);

        var speAccId = Guid.NewGuid();
        var manualAccId = Guid.NewGuid();
        db.Accounts.AddRange(
            new SharedAccount { Id = speAccId, Name = "SPE Customer", IsActive = true },
            new SharedAccount { Id = manualAccId, Name = "Manual Count Customer", IsActive = true });
        db.AccountProfiles.Add(new SamAccountProfile
        {
            AccountId = manualAccId,
            DeviceCount = 999,
            DeviceCountSource = "Manual",
            DeviceCountSetAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        db.AccountIdentifiers.Add(new SharedAccountIdentifier
        {
            Id = Guid.NewGuid(),
            AccountId = speAccId,
            IdentifierType = "snow_slm_customer_id",
            IdentifierValue = "cid-42",
            IsPrimary = true
        });
        var speConn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "SnowSLM",
            ConnectionName = "SPE UK",
            IsSpeShared = true,
            AuthMode = "BasicApiKey"
        };
        var dedicatedConn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            AccountId = manualAccId,
            PlatformType = "SnowSLM",
            ConnectionName = "Manual Dedicated",
            IsSpeShared = false,
            AuthMode = "BasicApiKey"
        };
        db.PlatformConnections.AddRange(speConn, dedicatedConn);
        await db.SaveChangesAsync();

        var speRes = await pipeline.UpsertAndProjectAsync(db, speConn, null, "technical_health",
        [
            new("cid-42", """
                {
                  "customerId": "cid-42",
                  "customerName": "SPE Customer",
                  "total": 400,
                  "inactive": 5,
                  "quarantined": 3,
                  "reporting": 360,
                  "reportingDays": 7,
                  "old90": 12,
                  "usersCount": 800,
                  "applicationsCount": 210,
                  "licencesCount": 1,
                  "errors": {},
                  "licences": [{"ref":"SLM-L1","product":"Snow Inventory","quantity":400,"start":"2026-01-01","end":"2027-01-01","vendor":"Flexera"}]
                }
                """, DateTimeOffset.UtcNow)
        ]);
        Assert.Equal(1, speRes.CanonicalProjectedCount);

        var check = await OrbitDbContext.On(db).PlatformChecks.SingleAsync(c => c.AccountId == speAccId);
        Assert.Equal("SnowSLM", check.SourcePlatform);
        Assert.Equal("Unknown", check.Status);
        Assert.Equal(12, check.StaleDeviceCount);
        Assert.Equal(3, check.QuarantineCount);

        var profile = await db.AccountProfiles.SingleAsync(p => p.AccountId == speAccId);
        Assert.Equal(400, profile.DeviceCount);
        Assert.Equal("SnowSLM", profile.DeviceCountSource);

        var accountProduct = await db.AccountProducts.SingleAsync(p => p.AccountId == speAccId);
        Assert.Equal("SnowSLM", accountProduct.Source);
        Assert.Equal("SLM-L1", accountProduct.SourceRef);

        // Hand-typed device count on dedicated account must NOT be overwritten
        await pipeline.UpsertAndProjectAsync(db, dedicatedConn, null, "technical_health",
        [
            new("cid-99", """{"customerId":"cid-99","total":123,"reporting":100,"old90":2,"errors":{}}""", DateTimeOffset.UtcNow)
        ]);
        var manualProfile = await db.AccountProfiles.SingleAsync(p => p.AccountId == manualAccId);
        Assert.Equal(999, manualProfile.DeviceCount);
        Assert.Equal("Manual", manualProfile.DeviceCountSource);
    }

    [Fact]
    public async Task FlexeraReleaseNotes_UpsertByUrl_ChecksEveryReadAndMarksChangesOnlyWhenTheTextChanges()
    {
        await using var db = CreateInMemoryDb();
        var pipeline = new ConnectorUpsertPipeline(NullLogger<ConnectorUpsertPipeline>.Instance);
        var conn = new SharedPlatformConnection
        {
            Id = Guid.NewGuid(),
            PlatformType = "FlexeraDocs",
            ConnectionName = "Flexera release notes",
            AuthMode = "None"
        };
        db.PlatformConnections.Add(conn);
        await db.SaveChangesAsync();

        const string url = "https://docs.flexera.com/release-notes/on-premises/snow-inventory/snow-inventory-agent-for-linux-7/";
        static ConnectorPolledRecord Page(string text, string hash, string html) => new(
            ExternalId: url,
            PayloadJson: System.Text.Json.JsonSerializer.Serialize(new
            {
                url,
                productSlug = "snow-inventory",
                productName = "Snow Inventory",
                pageSlug = "snow-inventory-agent-for-linux-7",
                title = "Snow Inventory Agent for Linux 7",
                contentText = text,
                contentHtml = html,
                contentSha256 = hash
            }),
            SourceUpdatedAt: null);

        var first = await pipeline.UpsertAndProjectAsync(db, conn, null, "release_notes", [Page("Fix 1", "aaa", "<p>Fix 1</p>")]);
        Assert.Equal(1, first.InsertedCount);
        Assert.Equal(1, first.CanonicalProjectedCount);
        var note = await db.VendorReleaseNotes.SingleAsync();
        Assert.Equal("Flexera", note.Vendor);
        Assert.Equal("Snow Inventory", note.ProductName);
        Assert.Equal(conn.Id, note.ConnectionId);
        var changedAt = note.LastChangedAt;
        var checkedAt = note.LastCheckedAt;
        var staged = await db.ConnectorRecords.SingleAsync();
        Assert.Equal("shared.vendor_release_notes", staged.CanonicalEntityTable);
        Assert.Null(staged.AccountId);

        await Task.Delay(20);
        var same = await pipeline.UpsertAndProjectAsync(db, conn, null, "release_notes", [Page("Fix 1", "aaa", "<p>Fix 1</p>")]);
        Assert.Equal(1, same.UnchangedCount);
        note = await db.VendorReleaseNotes.SingleAsync();
        Assert.True(note.LastCheckedAt > checkedAt);
        Assert.Equal(changedAt, note.LastChangedAt);

        await Task.Delay(20);
        await pipeline.UpsertAndProjectAsync(db, conn, null, "release_notes", [Page("Fix 1", "aaa", "<p class=\"new\">Fix 1</p>")]);
        note = await db.VendorReleaseNotes.SingleAsync();
        Assert.Equal(changedAt, note.LastChangedAt);
        Assert.Contains("class", note.ContentHtml);

        await Task.Delay(20);
        await pipeline.UpsertAndProjectAsync(db, conn, null, "release_notes", [Page("Fix 1\nFix 2", "bbb", "<p>Fix 1</p><p>Fix 2</p>")]);
        note = await db.VendorReleaseNotes.SingleAsync();
        Assert.True(note.LastChangedAt > changedAt);
        Assert.Equal("bbb", note.ContentSha256);
        Assert.Equal(1, await db.VendorReleaseNotes.CountAsync());
        Assert.Equal(0, await db.Cases.CountAsync());
    }
}
