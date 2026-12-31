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

    private static async Task Execute(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connection) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var command = new NpgsqlCommand(sql, conn);
        await command.ExecuteNonQueryAsync();
    }
}
