using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #786: the demo seeds on a real database, from the old state (seed staff archived), held to the app's own rules.</summary>
[Collection("Real PostgreSQL")]
public sealed class DemoSeedTests
{
    [Fact]
    public async Task The_consultancy_seed_follows_the_rules_and_runs_twice()
    {
        var name = $"samsync_demo_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            var db = Path.Combine(root.FullName, "db");
            foreach (var script in Directory.GetFiles(db, "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !Path.GetFileName(f).StartsWith("014_", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal).Append(Path.Combine(db, "demo", "demo_seed.sql")))
                await Execute(connection, await File.ReadAllTextAsync(script));
            await Execute(connection, "UPDATE shared.users SET is_active = false, archived_at = now()");

            var seed = await File.ReadAllTextAsync(Path.Combine(db, "demo", "demo_seed_consultancy.sql"));
            var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options;
            async Task<int[]> Counts()
            {
                await using var read = new SamSyncDbContext(options);
                return [await read.Users.CountAsync(), await read.ConsultancyProjects.CountAsync(), await read.ConsultancyTasks.CountAsync(),
                    await read.SowLines.CountAsync(), await read.Documents.CountAsync(), await read.AuditLogs.CountAsync(), await read.TimelineNotes.CountAsync(),
                    await read.TimeEntries.CountAsync()];
            }
            await Execute(connection, seed);
            var first = await Counts();
            await Execute(connection, seed);
            Assert.Equal(first, await Counts());

            await using var demo = new SamSyncDbContext(options);
            var users = await demo.Users.ToDictionaryAsync(u => u.Id);
            var projects = await demo.ConsultancyProjects.ToListAsync();
            Assert.All(projects, p => Assert.True(p.CjtUserId is Guid c && users[c].IsActive && TeamWork.Allows(users[c].TeamName, TeamWork.ProjectCjt), p.ProjectName));

            var states = new List<string>();
            foreach (var project in projects.Where(p => p.SowRequired))
            {
                var lines = await SowRules.LinesAsync(demo, project.Id, default);
                var tasks = await demo.ConsultancyTasks.Where(t => t.ProjectId == project.Id).OrderBy(t => t.SortOrder).ToListAsync();
                Assert.Equal(SowRules.Tasks(project.WorkTypeCode, null, lines, false).OrderBy(t => t.SortOrder),
                    tasks.Select(t => new SowTask(t.SowKey, t.TaskName, t.EstimatedHours, t.SortOrder)));
                foreach (var t in tasks)
                {
                    Assert.True(TeamWork.Allows(users[t.AssignedUserId!.Value].TeamName, TeamWork.ProjectTasks), t.TaskName);
                    if (t.StatusCode == SowRules.Completed) Assert.NotNull(t.ActualHours);
                    // Booked or done only where the API would have let it be
                    if ((t.BookedAt is not null || t.StatusCode == SowRules.Completed) && !t.SowOutOfDate)
                        Assert.Null(SowRules.Blocked(project, lines, t.SowKey, t.SowVersion, t.SowOutOfDate));
                }
                Assert.Null(SowRules.ProjectStatusProblem(project, lines, SowRules.NewStatus, project.StatusCode));
                var time = ProjectTime.Summary(true, project.EstimatedHours, tasks.Select(t => new TaskHours(t.EstimatedHours, t.ActualHours, t.StatusCode == SowRules.Completed)).ToList());
                states.Add($"{SowRules.State(lines)}/{SowRules.Version(lines)}/{project.StatusCode}/{time.State}/{tasks.Count(t => t.SowOutOfDate) > 0}/"
                           + ProjectTime.ReplaceReason(project, users[project.ConsultantUserId!.Value], TeamWork.Projects));
            }
            Assert.Equal(new[]
            {
                "Created/1/In Progress/OnTrack/False/", "Created/2/In Progress/OnTrack/True/", "None/1/New//False/",
                "Signed/1/Completed/OnTrack/False/", "Signed/1/In Progress/AtRisk/False/", "Signed/1/In Progress/OnTrack/False/",
                "Signed/1/In Progress/OnTrack/False/Left",
            }, states.Order(StringComparer.Ordinal));
        }
        finally
        {
            await Execute(TestEnvironment.Postgres, $"DROP DATABASE {name}");
        }
    }

    [Fact]
    public async Task The_server_seed_gives_the_intended_statuses_runs_twice_and_refuses_a_live_database()
    {
        var name = $"samsync_demo_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            var db = Path.Combine(root.FullName, "db");
            foreach (var script in Directory.GetFiles(db, "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !Path.GetFileName(f).StartsWith("014_", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal).Append(Path.Combine(db, "demo", "demo_seed.sql")))
                await Execute(connection, await File.ReadAllTextAsync(script));

            var seed = await File.ReadAllTextAsync(Path.Combine(db, "demo", "demo_seed_servers.sql"));
            var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options;
            async Task<int[]> Counts()
            {
                await using var read = new SamSyncDbContext(options);
                return [await read.MasterServers.CountAsync(), await read.ServerAccounts.CountAsync(), await read.MonitorServers.CountAsync(),
                    await read.ServerPerformanceLogs.CountAsync(), await read.AccountPlatforms.CountAsync(), await read.HotCustomerPeriods.CountAsync()];
            }
            await Execute(connection, seed);
            var first = await Counts();
            await Execute(connection, seed);
            Assert.Equal(first, await Counts());
            Assert.Equal(960, first[3]);   // 8 servers, 120 readings each

            await using var demo = new SamSyncDbContext(options);
            var statuses = new List<string>();
            foreach (var s in await demo.MasterServers.OrderBy(s => s.ServerName).ToListAsync())
            {
                T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)!;
                // What the seed says the monitor's last check-in came to must be what Sync's rules make of those readings
                var eval = ServerMonitorRules.Evaluate(new ServerHeartbeatRequest
                {
                    CpuUsagePercent = (int)s.LatestCpuUsagePct!, RamUsageGb = (double)s.LatestRamUsageGb!,
                    Drives = Read<List<ServerDrive>>(s.DrivesJson), Services = Read<List<ServerService>>(s.ServicesJson),
                    Folders = Read<List<ServerFolderStatus>>(s.FoldersJson),
                    Database = s.DatabaseJson is null ? null : Read<ServerDatabaseStatus>(s.DatabaseJson),
                }, s.RamGb);
                Assert.Equal(s.MonitorRag, eval.MonitorRag);
                Assert.True(await demo.ServerAccounts.AnyAsync(a => a.ServerId == s.Id), s.ServerName);
                statuses.Add($"{s.ServerName} {s.OverallRag}");
            }
            Assert.Equal(new[]
            {
                "DEMO-SIM-01 Green", "DEMO-SLM-01 Red", "DEMO-SLM-02 Amber", "DEMO-SLM-03 Green", "DEMO-SLM-04 Green",
                "DEMO-SPE2-APP-01 Green", "DEMO-SPE2-DB-01 Green", "DEMO-SPE3-APP-01 Amber",
            }, statuses);
            Assert.False(await demo.Accounts.AnyAsync(a => a.Name.Contains("(Dev)")));
            Assert.False(await demo.AccountRenewals.AnyAsync(r => r.RenewalValue == null));

            // The 30 day history on the server's page, and check-ins older than 90 days going at the next one
            var slm = await demo.MasterServers.SingleAsync(s => s.ServerName == "DEMO-SLM-01");
            var repo = new PostgresSamSyncRepository(demo, new PostgresOutboxMessageBus(demo), null);
            var history = await repo.GetServerHistoryAsync(slm.Id.ToString());
            Assert.InRange(history.Count, 30, 31);
            Assert.Equal(history.Select(h => h.Date).Distinct().Order(), history.Select(h => h.Date));
            Assert.Equal(await demo.ServerPerformanceLogs.Where(l => l.ServerId == slm.Id).MaxAsync(l => l.CpuUsagePct), history.Max(h => h.CpuPeakPercent));

            await Execute(connection, $"INSERT INTO samsync.server_performance_logs (server_id, checked_in_at, cpu_usage_pct, ram_usage_gb) SELECT id, now() - interval '91 days', 1, 1 FROM samsync.master_servers");
            await repo.RecordServerHeartbeatAsync(new ServerHeartbeatRequest { ServerId = slm.Id.ToString(), ServerName = slm.ServerName, CpuUsagePercent = 20, RamUsageGb = 10 });
            var old = await demo.ServerPerformanceLogs.AsNoTracking().Where(l => l.CheckedInAt < DateTimeOffset.UtcNow.AddDays(-90)).Select(l => l.ServerId).ToListAsync();
            Assert.Equal(7, old.Count);   // only its own went
            Assert.DoesNotContain(slm.Id, old);

            // The same script anywhere else is refused before it writes anything
            var live = $"samsync_live_test_{Guid.NewGuid():N}";
            var liveConnection = new NpgsqlConnectionStringBuilder(connection) { Database = live }.ConnectionString;
            await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {live}");
            try
            {
                var refused = await Assert.ThrowsAsync<PostgresException>(() => Execute(liveConnection, seed));
                Assert.Contains("only runs against a demo database", refused.MessageText);
            }
            finally
            {
                await Execute(TestEnvironment.Postgres, $"DROP DATABASE {live} WITH (FORCE)");
            }
        }
        finally
        {
            await Execute(TestEnvironment.Postgres, $"DROP DATABASE {name}");
        }
    }

    [Fact]
    public async Task The_showcase_seed_runs_twice_without_change_raises_nothing_and_loads_on_any_day()
    {
        var name = $"samsync_demo_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        var copies = new List<string> { name };
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            var db = Path.Combine(root.FullName, "db");
            foreach (var script in Directory.GetFiles(db, "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !Path.GetFileName(f).StartsWith("014_", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal)
                         .Concat(new[] { "demo_seed.sql", "demo_seed_consultancy.sql", "demo_seed_servers.sql" }.Select(f => Path.Combine(db, "demo", f))))
                await Execute(connection, await File.ReadAllTextAsync(script));
            var seed = await File.ReadAllTextAsync(Path.Combine(db, "demo", "demo_seed_showcase.sql"));

            // The days it is planned to be loaded on, and a weekend: each on its own copy
            foreach (var today in new[] { "2027-01-04", "2027-01-08", "2027-01-09" })
            {
                var copy = $"{name}_{copies.Count}";
                await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {copy} TEMPLATE {name}");
                copies.Add(copy);
                var other = new NpgsqlConnectionStringBuilder(connection) { Database = copy }.ConnectionString;
                await Execute(other, $"SET demo.today = '{today}';\n" + seed);
                Assert.Equal("", await Text(other, BookedOnADayOff));
            }

            const string Raised = "SELECT (SELECT count(*) FROM platform.outbox_events) || '/' || (SELECT count(*) FROM platform.notifications) || '/' || (SELECT count(*) FROM platform.outbound_sync_jobs)";
            var raised = await Text(connection, Raised);
            await Execute(connection, seed);
            var first = await Contents(connection);
            await Execute(connection, seed);
            Assert.Equal(first, await Contents(connection));
            Assert.Equal(raised, await Text(connection, Raised));

            foreach (var pair in (await Text(connection, "SELECT string_agg(DISTINCT coalesce(category, '') || '|' || coalesce(subcategory, ''), ';') FROM shared.cases WHERE NOT is_vendor_case")).Split(';'))
                Assert.True(CaseCategories.IsValid(pair.Split('|')[0], pair.Split('|')[1]), pair);
            Assert.InRange(int.Parse(await Text(connection, "SELECT count(*)::text FROM shared.cases WHERE NOT is_vendor_case")), 90, 115);
            Assert.Equal("0", await Text(connection, "SELECT count(*)::text FROM shared.cases WHERE description LIKE 'Made-up demo case%'"));
            Assert.Equal("5", await Text(connection, "SELECT count(*)::text FROM samsync.account_profiles WHERE is_hot_customer"));
            Assert.Equal("5/9", await Text(connection, "SELECT count(*) FILTER (WHERE ended_at IS NULL) || '/' || count(*) FILTER (WHERE ended_at IS NOT NULL) FROM samsync.hot_customer_periods"));
            // Nobody is in two places
            Assert.Equal("0", await Text(connection, "SELECT count(*)::text FROM samsync.calendar_events a JOIN samsync.calendar_events b ON a.organiser_user_id = b.organiser_user_id AND a.id < b.id AND a.starts_at < b.starts_at + make_interval(mins => b.duration_minutes) AND b.starts_at < a.starts_at + make_interval(mins => a.duration_minutes)"));

            // The new customer's project is what SowRules makes of its statement of work
            var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options;
            await using (var demo = new SamSyncDbContext(options))
            {
                var project = await demo.ConsultancyProjects.SingleAsync(p => p.ProjectName == "Lamna Healthcare Snow Atlas onboarding");
                var lines = await SowRules.LinesAsync(demo, project.Id, default);
                var tasks = await demo.ConsultancyTasks.Where(t => t.ProjectId == project.Id).OrderBy(t => t.SortOrder).ToListAsync();
                Assert.Equal(SowRules.Tasks(project.WorkTypeCode, null, lines, false).OrderBy(t => t.SortOrder),
                    tasks.Select(t => new SowTask(t.SowKey, t.TaskName, t.EstimatedHours, t.SortOrder)));
                Assert.Equal("Signed/1", $"{SowRules.State(lines)}/{SowRules.Version(lines)}");
            }

            var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                var live = $"samsync_live_test_{Guid.NewGuid():N}";
                await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {live}");
                try { await Execute(new NpgsqlConnectionStringBuilder(connection) { Database = live }.ConnectionString, seed); }
                finally { await Execute(TestEnvironment.Postgres, $"DROP DATABASE {live} WITH (FORCE)"); }
            });
            Assert.Contains("only runs against a demo database", refused.MessageText);
        }
        finally
        {
            foreach (var copy in copies)
                await Execute(TestEnvironment.Postgres, $"DROP DATABASE {copy} WITH (FORCE)");
        }
    }

    [Fact]
    public async Task The_quarterly_seed_tells_its_story_on_the_demo_days_and_runs_twice()
    {
        var name = $"samsync_demo_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        var copies = new List<string> { name };
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            var db = Path.Combine(root.FullName, "db");
            foreach (var script in Directory.GetFiles(db, "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !Path.GetFileName(f).StartsWith("014_", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal)
                         .Concat(new[] { "demo_seed.sql", "demo_seed_consultancy.sql", "demo_seed_servers.sql", "demo_seed_showcase.sql" }.Select(f => Path.Combine(db, "demo", f))))
                await Execute(connection, await File.ReadAllTextAsync(script));
            var seed = await File.ReadAllTextAsync(Path.Combine(db, "demo", "demo_seed_quarterly.sql"));

            const string Untouched = "SELECT (SELECT count(*) FROM shared.cases) || '/' || (SELECT count(*) FROM platform.outbox_events) || '/' || (SELECT count(*) FROM platform.notifications) || '/' || (SELECT count(*) FROM platform.outbound_sync_jobs) || '/' || (SELECT count(*) FROM samsync.account_profiles WHERE is_hot_customer)";
            var before = await Text(connection, Untouched);

            // The demo's own days, each as if everything had been loaded then as far as this seed goes
            foreach (var day in new[] { "2027-01-04", "2027-01-08" })
            {
                var copy = $"{name}_{copies.Count}";
                await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {copy} TEMPLATE {name}");
                copies.Add(copy);
                var other = new NpgsqlConnectionStringBuilder(connection) { Database = copy }.ConnectionString;
                await Execute(other, $"SET demo.today = '{day}';\n" + seed);
                Assert.Equal("", await Text(other, BookedOnADayOff));
            }

            await Execute(connection, seed);
            var first = await Contents(connection);
            await Execute(connection, seed);
            Assert.Equal(first, await Contents(connection));
            Assert.Equal(before, await Text(connection, Untouched));

            await using var demo = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            var today = LondonClock.Today();
            var quarter = QuarterlyFigures.Quarter.Default(today);
            var report = QuarterlyFigures.Compute(await QuarterlyReader.ReadAsync(demo, quarter, default), quarter, today);
            // Every quarter of the trend has customers, and the business has grown
            var customers = report.Headlines.Single(h => h.Id == "customers").Trend;
            Assert.All(customers, p => Assert.True(p.Value > 10, p.Quarter));
            Assert.True(customers[^1].Value >= customers[0].Value);
            Assert.All(report.Sections, s => Assert.True(s.Tables.Count > 0, s.Id));
            Assert.NotEmpty(report.Insights);
        }
        finally
        {
            foreach (var copy in copies)
                await Execute(TestEnvironment.Postgres, $"DROP DATABASE {copy} WITH (FORCE)");
        }
    }

    // Anything the showcase books, or says was done, on a weekend or holiday
    private const string BookedOnADayOff = """
        SELECT coalesce(string_agg(what || ' ' || d, ', '), '') FROM (
            SELECT 'activity' AS what, activity_date AS d FROM samsync.account_activities
            UNION ALL SELECT 'follow up', follow_up_date FROM samsync.account_activities
            UNION ALL SELECT 'next action', next_action_due FROM shared.account_renewals WHERE next_action_due IS NOT NULL
            UNION ALL SELECT 'milestone', due_date FROM samsync.vendor_audit_milestones
            UNION ALL SELECT 'review', review_date FROM samsync.account_plan_items
            UNION ALL SELECT 'diary', scheduled_date FROM samsync.calendar_events
            UNION ALL SELECT 'task', (booked_at AT TIME ZONE 'Europe/London')::date FROM samsync.consultancy_tasks WHERE booked_at IS NOT NULL AND playbook_run_id IS NULL AND project_id IS NOT NULL
            UNION ALL SELECT 'time', entry_date FROM samsync.time_entries
        ) x WHERE extract(isodow FROM d) > 5 OR to_char(d, 'MM-DD') IN ('12-25', '12-26', '12-28', '01-01')
        """;

    // A fingerprint of every table's rows
    private static async Task<string> Contents(string connection)
    {
        var sql = await Text(connection, "SELECT string_agg(format('SELECT %L || md5(coalesce(string_agg(t::text, %L ORDER BY t::text), %L)) AS h FROM %I.%I t', table_schema || '.' || table_name || ' ', ';', '', table_schema, table_name), ' UNION ALL ') FROM information_schema.tables WHERE table_schema IN ('shared', 'samsync', 'orbit') AND table_type = 'BASE TABLE'");
        return await Text(connection, $"SELECT string_agg(h, E'\\n' ORDER BY h) FROM ({sql}) x");
    }

    private static async Task<string> Text(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connection) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var command = new NpgsqlCommand(sql, conn);
        return Convert.ToString(await command.ExecuteScalarAsync()) ?? "";
    }

    private static async Task Execute(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connection) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var command = new NpgsqlCommand(sql, conn);
        await command.ExecuteNonQueryAsync();
    }
}
