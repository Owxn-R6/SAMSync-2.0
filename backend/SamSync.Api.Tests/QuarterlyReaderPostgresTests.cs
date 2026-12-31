using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSyncOrbit.SharedData;
using Xunit;
using Q = SamSync.Api.Data.QuarterlyFigures;

namespace SamSync.Api.Tests;

/// <summary>The quarterly report's queries on a database shaped like live: many customers, sparse values, 86 retired on the day they were imported.</summary>
[Collection("Real PostgreSQL")]
public sealed class QuarterlyReaderPostgresTests
{
    private const string Shape = """
        INSERT INTO shared.accounts (id, name, is_active) SELECT md5('a' || n)::uuid, 'Customer ' || n, true FROM generate_series(1, 600) n;
        UPDATE shared.accounts SET retired_at = '2026-12-14', is_active = false WHERE id IN (SELECT md5('a' || n)::uuid FROM generate_series(515, 600) n);
        INSERT INTO shared.account_renewals (id, account_id, start_date, end_date, renewal_value)
            SELECT md5('r' || n)::uuid, md5('a' || n)::uuid, DATE '2023-01-01' + n * 2, DATE '2026-02-01' + n * 2, CASE WHEN n % 3 = 0 THEN 1000 END
            FROM generate_series(1, 540) n;
        INSERT INTO shared.products (id, product_name, product_set, product_vendor) VALUES (md5('p')::uuid, 'Made up product', 'Platform', 'Made up');
        INSERT INTO shared.account_products (id, account_id, product_id) SELECT md5('ap' || n)::uuid, md5('a' || n)::uuid, md5('p')::uuid FROM generate_series(1, 600) n;
        INSERT INTO shared.renewal_products (renewal_id, account_product_id) SELECT md5('r' || n)::uuid, md5('ap' || n)::uuid FROM generate_series(1, 100) n;
        -- Snow Atlas read a licence for a customer retired without a contract: not a contract with us, and not a service
        INSERT INTO shared.account_renewals (id, account_id, start_date, end_date, source) VALUES (md5('read')::uuid, md5('a600')::uuid, '2026-06-01', '2027-06-01', 'connector');
        INSERT INTO shared.account_products (id, account_id, product_id, source, source_ref) VALUES (md5('readp')::uuid, md5('a600')::uuid, md5('p')::uuid, 'SnowAtlas', 'LIC-1');
        INSERT INTO shared.renewal_products (renewal_id, account_product_id) VALUES (md5('read')::uuid, md5('readp')::uuid);
        INSERT INTO shared.cases (id, account_id, case_number, opened_at, short_description)
            SELECT md5('c' || n)::uuid, md5('a' || (1 + n % 600))::uuid, 'CS' || n, TIMESTAMPTZ '2026-01-01' + (n % 360) * INTERVAL '1 day', 'Made up' FROM generate_series(1, 3000) n;
        INSERT INTO shared.contact_survey_responses (id, account_id, survey_type, score, responded_on) VALUES (md5('s')::uuid, md5('a1')::uuid, 'NPS', 9, '2026-12-01');
        INSERT INTO samsync.consultancy_projects (id, account_id, project_name) VALUES (md5('pr')::uuid, md5('a1')::uuid, 'Made up project');
        """;

    [Fact]
    public async Task Reads_a_live_shaped_database()
    {
        var name = $"samsync_demo_quarterly_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            foreach (var script in Directory.GetFiles(Path.Combine(root.FullName, "db"), "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !Path.GetFileName(f).StartsWith("014_", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal))
                await Execute(connection, await File.ReadAllTextAsync(script));
            await Execute(connection, Shape);

            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            var quarter = new Q.Quarter(new DateOnly(2026, 11, 1));
            var data = await QuarterlyReader.ReadAsync(db, quarter, default);
            Assert.DoesNotContain(data.Contracts, c => c.Start == new DateOnly(2026, 6, 1) && c.End == new DateOnly(2027, 6, 1));
            Assert.Single(data.Products, p => p.Account == data.Customers.Single(c => c.Name == "Customer 600").Id);
            var report = Q.Compute(data, quarter, new DateOnly(2027, 1, 5));

            var joining = report.Sections.Single(s => s.Id == "joining");
            int F(string label) => int.Parse(joining.Figures.Single(f => f.Label == label).Value.Replace(",", ""));
            Assert.Equal(F("Now"), F("At the start") + F("Joined") + F("Returned") - F("Left"));
            Assert.Equal(60, joining.Tables[0].Rows.Count(r => (string?)r[1].V == "Left, date not known")); // 86 retired, 26 of them have a contract
            Assert.Contains(joining.Notes, n => n.Contains("no contract dates"));
            Assert.Equal("1 answer", report.Sections.Single(s => s.Id == "cases").Figures.Single(f => f.Label == "NPS").Note);
            Assert.Equal(10, report.Sections.Count);

            // Saving the choice of sections keeps what ORBIT holds in the same column, and drops ids that don't exist
            await Execute(connection, """
                INSERT INTO shared.users (id, full_name, email, app_role) VALUES (md5('u')::uuid, 'Made Up', 'made.up@example.com', 'CJT');
                INSERT INTO shared.user_preferences (user_id, dashboard_prefs_json) VALUES (md5('u')::uuid, '{"orbitNewsSeen":"x"}');
                """);
            var controller = new QuarterlyReportController(new ServiceCollection().AddSingleton(db).BuildServiceProvider(), null!)
            {
                ControllerContext = new() { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "made.up@example.com")])) } },
            };
            Assert.Equal(Q.DefaultSections, (await controller.Sections(default)).Sections);
            await controller.SaveSections(new(["workload", "joining", "nonsense"], true), default);
            var saved = await controller.Sections(default);
            Assert.Equal("joining,workload True", $"{string.Join(",", saved.Sections)} {saved.Short}");
            db.ChangeTracker.Clear();
            Assert.Contains(await db.UserPreferences.ToListAsync(), p => p.DashboardPrefsJson.Contains("orbitNewsSeen") && p.DashboardPrefsJson.Contains("workload"));
        }
        finally
        {
            await Execute(TestEnvironment.Postgres, $"DROP DATABASE {name}");
        }
    }

    private static async Task Execute(string connection, string sql)
    {
        await using var c = new NpgsqlConnection(connection);
        await c.OpenAsync();
        await using var command = new NpgsqlCommand(sql, c) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}
