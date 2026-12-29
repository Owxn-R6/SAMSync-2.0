using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issue #150: open ServiceNow cases with no reply from our team within their working-hours limit go to the Leads.</summary>
public sealed class EscalationTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    [Fact]
    public void Bank_holidays_follow_the_England_and_Wales_rules_with_substitute_days()
    {
        // As published on gov.uk
        Assert.Equal([D(2026, 1, 1), D(2026, 4, 3), D(2026, 4, 6), D(2026, 5, 4), D(2026, 5, 25), D(2026, 8, 31), D(2026, 12, 25), D(2026, 12, 28)],
            WorkingTime.BankHolidays(2026).Order());
        Assert.Equal([D(2027, 1, 1), D(2027, 3, 26), D(2027, 3, 29), D(2027, 5, 3), D(2027, 5, 31), D(2027, 8, 30), D(2027, 12, 27), D(2027, 12, 28)],
            WorkingTime.BankHolidays(2027).Order());
        // Christmas on a Sunday: Boxing Day stays Monday, Christmas moves to Tuesday; New Year on a Saturday moves to Monday
        Assert.Contains(D(2022, 12, 27), WorkingTime.BankHolidays(2022));
        Assert.Contains(D(2022, 1, 3), WorkingTime.BankHolidays(2022));
        Assert.False(WorkingTime.IsWorkingDay(D(2026, 12, 26)));
        Assert.True(WorkingTime.IsWorkingDay(D(2026, 12, 29)));
    }

    [Fact]
    public void Working_hours_skip_nights_weekends_and_bank_holidays_in_UK_time()
    {
        DateTimeOffset Utc(int m, int d, int h, int min = 0) => new(2026, m, d, h, min, 0, TimeSpan.Zero);
        Assert.Equal(4, WorkingTime.HoursBetween(Utc(12, 2, 9), Utc(12, 2, 13)));
        // Wednesday 16:30 to Thursday 10:00: one hour, then one
        Assert.Equal(2, WorkingTime.HoursBetween(Utc(12, 2, 16, 30), Utc(12, 3, 10)));
        // Friday 17:00 to Monday 09:30 (GMT in winter)
        Assert.Equal(1, WorkingTime.HoursBetween(Utc(12, 4, 17), Utc(12, 7, 9, 30)));
        // Thursday 24 Dec 17:00 to Tuesday 29 Dec 09:00: Christmas, the weekend and the Boxing Day substitute are closed
        Assert.Equal(0.5, WorkingTime.HoursBetween(Utc(12, 24, 17), Utc(12, 29, 9)));
        // British Summer Time: 08:00 UTC is 09:00 in London
        Assert.Equal(1, WorkingTime.HoursBetween(new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 7, 1, 9, 0, 0, TimeSpan.Zero)));
        Assert.Equal(0, WorkingTime.HoursBetween(Utc(12, 3, 10), Utc(12, 2, 10)));
    }

    [Fact]
    public void Limits_default_by_priority_halve_for_HOT_and_ignore_nonsense()
    {
        var t = EscalationThresholds.Parse(null);
        Assert.Equal((4, 8.5, 25.5, 25.5), (t.HoursFor("1 - Critical", false), t.HoursFor("P2", false), t.HoursFor("3 - Moderate", false), t.HoursFor(null, false)));
        Assert.Equal((2, 4.25, 12.75), (t.HoursFor("1 - Critical", true), t.HoursFor("2 - High", true), t.HoursFor("4 - Low", true)));
        Assert.Equal(["system", "guest"], t.AutomatedUsers);
        var custom = EscalationThresholds.Parse("""{"p1Hours":2,"p2Hours":0,"p3Hours":"x","automatedUsers":["svc.flow"," "]}""");
        Assert.Equal((2, 8.5, 25.5), (custom.P1Hours, custom.P2Hours, custom.P3Hours));
        Assert.Equal(["svc.flow"], custom.AutomatedUsers);
        Assert.Equal(new EscalationThresholds().P1Hours, EscalationThresholds.Parse("not json").P1Hours);
    }

    [Fact]
    public async Task HOT_customers_cases_escalate_at_half_the_limit()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        // Wednesday 2 Dec 2026, 15:00 UK; both cases last heard from at 09:00, six working hours ago
        var now = new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);
        var hot = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        var calm = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam" };
        db.Accounts.AddRange(hot, calm);
        db.AccountProfiles.Add(new SamAccountProfile { AccountId = hot.Id, IsHotCustomer = true });
        SharedCase Case(SharedAccount a) => new()
        {
            Id = Guid.NewGuid(), AccountId = a.Id, CaseNumber = $"CS-{a.Name}", Priority = "2 - High", ServicenowCaseId = Guid.NewGuid().ToString("N"),
            OpenedAt = now.AddDays(-5), LastHumanResponseAt = now.AddHours(-6), HumanResponseCheckedAt = now
        };
        db.Cases.AddRange(Case(hot), Case(calm), new SharedCase
        {
            // A vendor case is out of scope however quiet
            Id = Guid.NewGuid(), AccountId = hot.Id, CaseNumber = "FLX-1", IsVendorCase = true, CaseSource = "Flexera", OpenedAt = now.AddDays(-60)
        });
        await db.SaveChangesAsync();

        var item = Assert.Single(await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None));
        Assert.Equal(("CS-Contoso", true, 4.25, 6.0), (item.Title, item.IsHot, item.LimitHours, item.HoursQuiet));
        Assert.Equal("Not yet notified", item.State);
        // Issue #655: Fabrikam is 6 of 8.5 hours in, so it shows once "near" reaches that far
        Assert.Single(await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None, atShare: 0.75));
        Assert.Equal(2, (await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None, atShare: 0.7)).Count);
    }

    // Issue #547: a managed service contract's SLA policy replaces the rule's limits, HOT still halves, anything else changes nothing
    [Fact]
    public async Task A_managed_service_contracts_SLA_policy_sets_its_cases_limits()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        // Wednesday 2 Dec 2026, 15:00 UK; every case last heard from at 12:00, three working hours ago
        var now = new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);
        var gold = new SlaPolicy(Guid.NewGuid(), "Gold", 2, 3, 8, 8);
        db.AppSettings.Add(new SharedAppSetting { Key = SlaPolicy.Key, Value = System.Text.Json.JsonSerializer.Serialize(new[] { gold }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) });
        SharedAccount Account(string name, bool managed, Guid? policy, bool hot = false)
        {
            var a = new SharedAccount { Id = Guid.NewGuid(), Name = name };
            db.Accounts.Add(a);
            db.AccountProfiles.Add(new SamAccountProfile { AccountId = a.Id, IsManagedService = managed, SlaPolicyId = policy, IsHotCustomer = hot });
            db.Cases.Add(new SharedCase
            {
                Id = Guid.NewGuid(), AccountId = a.Id, CaseNumber = $"CS-{name}", Priority = "2 - High", ServicenowCaseId = Guid.NewGuid().ToString("N"),
                OpenedAt = now.AddDays(-5), LastHumanResponseAt = now.AddHours(-3), HumanResponseCheckedAt = now
            });
            return a;
        }
        Account("Contract", managed: true, gold.Id);
        Account("HotContract", managed: true, gold.Id, hot: true);
        Account("Lapsed", managed: false, gold.Id);           // no longer a managed service: the rule's limits
        Account("Removed", managed: true, Guid.NewGuid());    // a policy an Admin removed: the rule's limits
        Account("Default", managed: true, null);
        await db.SaveChangesAsync();

        var items = await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None);
        Assert.Equal(["CS-HotContract", "CS-Contract"], items.Select(i => i.Title));
        Assert.Equal((1.5, "Gold"), (items[0].LimitHours, items[0].SlaPolicy));
        Assert.Equal((3.0, "Gold"), (items[1].LimitHours, items[1].SlaPolicy));
        // Passed in (live's, in demo mode), the list wins over what this database holds
        Assert.Empty(await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None, []));
    }

    [Fact]
    public async Task Journal_reply_from_our_team_counts_syncs_and_customers_dont_and_the_team_Leads_hear_once()
    {
        var requests = new List<HttpRequestMessage>();
        var now = DateTimeOffset.UtcNow;
        string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        var (quietId, answeredId) = (new string('a', 32), new string('b', 32));
        var journal = new List<object>
        {
            Entry(quietId, "svc.sync", At(now.AddMinutes(-5))),   // the connection's own user: a sync
            Entry(quietId, "SYSTEM", At(now.AddMinutes(-4))),     // a system user, any case
            Entry(quietId, "pat.customer", At(now.AddMinutes(-3))), // a contact on the account: the customer
            Entry(quietId, "kim.other", At(now.AddMinutes(-2))),    // in ServiceNow but neither ours nor a contact
            Entry(answeredId, "jo.park", At(now.AddMinutes(-10)))  // in the case's assignment group
        };
        var samSysId = new string('5', 32);
        object SnUser(string name, string sysId, string email) => new { sys_id = new { value = sysId }, user_name = new { value = name }, email = new { value = email } };
        var snUsers = new[] { SnUser("jo.park", new string('1', 32), "jo@partner.test"), SnUser("sam.lee", samSysId, "sam.lee@partner.test"),
            SnUser("pat.customer", new string('2', 32), "pat@customer.test"), SnUser("kim.other", new string('3', 32), "kim@elsewhere.test") };
        // Dot-walked field names, as ServiceNow returns them
        object Member(string user, string group) => new Dictionary<string, object>
            { ["sys_id"] = new { value = Guid.NewGuid().ToString("N") }, ["user.user_name"] = new { value = user }, ["group"] = new { value = "g", display_value = group } };
        var members = new[] { Member("jo.park", "SAM Support"), Member("kim.other", "Other Group") };
        await using var factory = new AutomationTestHostFactory(req =>
        {
            requests.Add(req);
            return req.RequestUri!.AbsolutePath switch
            {
                "/api/now/table/sys_user" => AutomationTestHostFactory.JsonResponse(new { result = snUsers }),
                "/api/now/table/sys_user_grmember" => AutomationTestHostFactory.JsonResponse(new { result = members }),
                _ => AutomationTestHostFactory.JsonResponse(new { result = journal })
            };
        });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);

        var conn = new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", BaseUrl = "https://example.service-now.com", AuthMode = "Basic" };
        db.PlatformConnections.Add(conn);
        await scope.ServiceProvider.GetRequiredService<IConnectorSecretStore>()
            .SaveAsync(conn.Id, null, new ConnectorCredentials(Username: "svc.sync", Password: "pw"), null);
        SharedUser User(string name, string role, string? team) => new() { Id = Guid.NewGuid(), FullName = name, Email = $"{name[..3]}@example.test", AppRole = role, TeamName = team };
        var owner = User("Sam Lee", "Support", "SAM Support");
        owner.ServicenowUserId = samSysId;
        var teamLead = User("Alex Kim", "Lead", "SAM Support");
        var otherLead = User("Chris Fox", "Lead", "Consultancy");
        db.Users.AddRange(owner, teamLead, otherLead);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        db.Accounts.Add(account);
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Pat Customer", SnowPortalUsername = "pat.customer" });
        SharedCase Case(string number, string sysId, Guid? assigned = null) => new()
        {
            Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = number, Priority = "3 - Moderate", ServicenowCaseId = sysId,
            AssignedUserId = assigned, AssignmentGroup = "SAM Support", OpenedAt = now.AddDays(-30), ServicenowUpdatedAt = now.AddMinutes(-5)
        };
        var quiet = Case("CS-QUIET", quietId, owner.Id);
        var answered = Case("CS-ANSWERED", answeredId, owner.Id);
        var unowned = Case("CS-UNOWNED", new string('c', 32));
        db.Cases.AddRange(quiet, answered, unowned);
        foreach (var c in new[] { quiet, answered, unowned })
            db.ConnectorRecords.Add(new SharedConnectorRecord { Id = Guid.NewGuid(), ConnectionId = conn.Id, PlatformType = "ServiceNow", DatasetKey = "cases", ExternalId = c.ServicenowCaseId! });
        await db.SaveChangesAsync();

        Task Run() => worker.RunJobAsync(Escalations.JobKey, "Manual", CancellationToken.None);
        async Task<List<string>> Sent() => await db.OutboxEvents.Where(e => e.EventType == "samsync.escalation.lead").Select(e => e.PayloadJson).ToListAsync();

        await Run();
        await Run();

        // Read only: nothing but GETs on the journal, the writers and their groups
        Assert.NotEmpty(requests);
        Assert.All(requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        Assert.All(requests, r => Assert.Contains(r.RequestUri!.AbsolutePath, new[] { "/api/now/table/sys_journal_field", "/api/now/table/sys_user", "/api/now/table/sys_user_grmember" }));
        Assert.Contains("elementINcomments%2Cwork_notes", requests[0].RequestUri!.Query);
        await db.Entry(quiet).ReloadAsync();
        await db.Entry(answered).ReloadAsync();
        Assert.Null(quiet.LastHumanResponseAt);
        Assert.NotNull(quiet.HumanResponseCheckedAt);
        Assert.Equal(now.AddMinutes(-10).ToUnixTimeSeconds(), answered.LastHumanResponseAt!.Value.ToUnixTimeSeconds());

        // The owned case to their team's Lead only, the unowned one to every Lead; the second run sends nothing more
        var sent = await Sent();
        Assert.Equal(2, sent.Count);
        var toTeam = Assert.Single(sent, p => p.Contains("CS-QUIET"));
        Assert.Contains(teamLead.Id.ToString(), toTeam);
        Assert.DoesNotContain(otherLead.Id.ToString(), toTeam);
        var toAll = Assert.Single(sent, p => p.Contains("CS-UNOWNED"));
        Assert.Contains(teamLead.Id.ToString(), toAll);
        Assert.Contains(otherLead.Id.ToString(), toAll);
        Assert.DoesNotContain(sent, p => p.Contains("CS-ANSWERED"));

        // Acknowledged: no new notice until a whole limit has passed again with no response
        db.AuditLogs.Add(new SharedAuditLog { Id = Guid.NewGuid(), Action = Escalations.Acknowledged, EntityId = quiet.Id, DiffJson = """{"note":"Chasing","by":"Alex Kim"}""", OccurredAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var acked = (await Escalations.ReadAsync(db, new EscalationThresholds(), DateTimeOffset.UtcNow, CancellationToken.None)).Single(i => i.Id == quiet.Id);
        Assert.Equal(("Acknowledged", "Alex Kim", "Chasing"), (acked.State, acked.AcknowledgedBy, acked.AcknowledgementNote));
        await Run();
        Assert.Equal(2, (await Sent()).Count);
        foreach (var row in await db.AuditLogs.Where(a => a.Action == Escalations.Acknowledged).ToListAsync()) row.OccurredAt = now.AddDays(-20);
        foreach (var row in await db.AuditLogs.Where(a => a.Action == Escalations.LeadNotified).ToListAsync()) row.OccurredAt = now.AddDays(-21);
        await db.SaveChangesAsync();
        await Run();
        Assert.Equal(2, (await Sent()).Count(p => p.Contains("CS-QUIET")));

        // A reply from our team (a Sync user, matched by sys_id) clears it; closing clears the other
        journal.Add(Entry(quietId, "sam.lee", At(DateTimeOffset.UtcNow)));
        unowned.State = "Closed";
        await db.SaveChangesAsync();
        await Run();
        Assert.Empty(await Escalations.ReadAsync(db, new EscalationThresholds(), DateTimeOffset.UtcNow, CancellationToken.None));
    }

    [Fact]
    public async Task Only_our_teams_replies_reset_the_clock_customers_and_strangers_dont()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var now = new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        db.Accounts.Add(account);
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Sam Lee", Email = "sam@partner.test", AppRole = "Support" });
        db.Contacts.Add(new SharedContact { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Pat", Email = "pat@customer.test" });
        SharedCase Case(char id) => new()
        {
            Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = $"CS-{id}", Priority = "3 - Moderate", ServicenowCaseId = new string(id, 32),
            AssignmentGroup = "SAM Support", OpenedAt = now.AddDays(-5)
        };
        var (byEmail, byGroup, byCustomer, byStranger, customerInGroup) = (Case('a'), Case('b'), Case('c'), Case('d'), Case('e'));
        db.Cases.AddRange(byEmail, byGroup, byCustomer, byStranger, customerInGroup);
        await db.SaveChangesAsync();

        var at = now.AddHours(-1);
        CaseJournalEntry E(SharedCase c, string by) => new(c.ServicenowCaseId!, by, at);
        var reader = new FakeJournal(new CaseJournal(
            [E(byEmail, "SAM@partner.test"), E(byGroup, "jo.park"), E(byCustomer, "pat.c"), E(byStranger, "kim.other"), E(customerInGroup, "pat.c")],
            db.Cases.Local.Select(c => c.ServicenowCaseId!).ToHashSet(), [],
            [
                new("jo.park", "1", "jo@partner.test", ["SAM Support"]),
                // A customer contact (matched by email) counts as the customer even when in the group
                new("pat.c", "2", "pat@customer.test", ["SAM Support"]),
                new("kim.other", "3", "kim@elsewhere.test", ["Other Group"])
            ]));
        Assert.Equal(5, await CaseResponses.RefreshAsync(db, reader, new EscalationThresholds(), now, CancellationToken.None));

        Assert.NotNull(byEmail.LastHumanResponseAt);
        Assert.NotNull(byGroup.LastHumanResponseAt);
        Assert.Null(byCustomer.LastHumanResponseAt);
        Assert.Null(byStranger.LastHumanResponseAt);
        Assert.Null(customerInGroup.LastHumanResponseAt);
        // The customer's comment leaves the case escalating
        Assert.Contains(await Escalations.ReadAsync(db, new EscalationThresholds(), now, CancellationToken.None), i => i.Id == byCustomer.Id);
    }

    // The queries against real PostgreSQL: the ids lists, the new case columns and the audit spell
    [Fact]
    public async Task Refresh_and_read_run_on_Postgres()
    {
        var name = $"samsync_esc_{Guid.NewGuid():N}";
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Sql(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            await Sql(connection, "CREATE EXTENSION citext");
            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var now = DateTimeOffset.UtcNow;
            var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
            var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Alex Kim", Email = "alex@example.test", AppRole = "Lead" };
            var c = new SharedCase { Id = Guid.NewGuid(), AccountId = account.Id, CaseNumber = "CS1", Priority = "1 - Critical", ServicenowCaseId = new string('a', 32), OpenedAt = now.AddDays(-30) };
            db.AddRange(account, lead, c);
            db.AuditLogs.Add(new SharedAuditLog { Id = Guid.NewGuid(), Action = Escalations.Acknowledged, EntitySchema = "shared", EntityTable = "cases", EntityId = c.Id, DiffJson = """{"note":"On it","by":"Alex Kim"}""", OccurredAt = now.AddDays(-1) });
            await db.SaveChangesAsync();

            var reader = new FakeJournal(new CaseJournal([new(c.ServicenowCaseId!, "svc.flow", now.AddHours(-1))], new HashSet<string> { c.ServicenowCaseId! }, ["svc.flow"], []));
            Assert.Equal(1, await CaseResponses.RefreshAsync(db, reader, new EscalationThresholds(), now, CancellationToken.None));

            await using var fresh = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            var stored = await fresh.Cases.SingleAsync();
            Assert.Null(stored.LastHumanResponseAt);
            Assert.NotNull(stored.HumanResponseCheckedAt);
            var item = Assert.Single(await Escalations.ReadAsync(fresh, new EscalationThresholds(), now, CancellationToken.None));
            Assert.Equal(("Acknowledged", "On it"), (item.State, item.AcknowledgementNote));
        }
        finally
        {
            Npgsql.NpgsqlConnection.ClearAllPools();
            await Sql(TestEnvironment.Postgres, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Sql(string connection, string sql)
    {
        await using var conn = new Npgsql.NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class FakeJournal(CaseJournal journal) : ICaseJournalReader
    {
        public Task<CaseJournal> ReadAsync(SamSyncDbContext db, IReadOnlyCollection<string> caseSysIds, DateTimeOffset since, CancellationToken ct) => Task.FromResult(journal);
    }

    private static object Entry(string caseSysId, string by, string on) => new
    {
        sys_id = new { value = Guid.NewGuid().ToString("N") },
        element_id = new { value = caseSysId },
        sys_created_by = new { value = by, display_value = by },
        sys_created_on = new { value = on, display_value = on }
    };
}
