using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>db/163 on a real database: the backfill, the tick following the SAM Intelligence product, and ending a line.</summary>
[Collection("Real PostgreSQL")]
public sealed class ManagedServiceProductPostgresTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task The_tick_is_backfilled_once_and_then_follows_the_product()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(root.FullName, "db"))) root = root.Parent!;
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(root.FullName, "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
                .Order(StringComparer.Ordinal).ToList();
            var managed = scripts.Single(f => f.EndsWith("163_managed_service_follows_sam_intelligence.sql", StringComparison.Ordinal));
            foreach (var script in scripts.Where(f => string.CompareOrdinal(f, managed) < 0)) await Execute(connection, await File.ReadAllTextAsync(script));

            // Two ticked customers from before the script: one with a current renewal, one with none. The first also has a
            // licence renewal a connector made, ending later
            Guid withRenewal = Guid.NewGuid(), without = Guid.NewGuid(), renewal = Guid.NewGuid(), licence = Guid.NewGuid();
            await Execute(connection, $"""
                INSERT INTO shared.accounts (id, name) VALUES ('{withRenewal}', 'Contoso'), ('{without}', 'Fabrikam');
                INSERT INTO samsync.account_profiles (account_id, is_managed_service) VALUES ('{withRenewal}', true), ('{without}', true);
                INSERT INTO shared.account_renewals (id, account_id, start_date, end_date) VALUES ('{renewal}', '{withRenewal}', CURRENT_DATE - 30, CURRENT_DATE + 30);
                INSERT INTO shared.products (id, product_name, product_set, product_vendor) VALUES ('{licence}', 'Licence', 'Snow', 'x');
                INSERT INTO shared.account_products (id, account_id, product_id, source) VALUES ('{licence}', '{withRenewal}', '{licence}', 'SnowAtlas');
                INSERT INTO shared.account_renewals (id, account_id, start_date, end_date) VALUES ('{licence}', '{withRenewal}', CURRENT_DATE - 30, CURRENT_DATE + 900);
                INSERT INTO shared.renewal_products (renewal_id, account_product_id) VALUES ('{licence}', '{licence}');
                """);
            var sql = await File.ReadAllTextAsync(managed);
            await Execute(connection, sql);
            await Execute(connection, sql);   // safe to run again

            const string lines = "SELECT count(*) FROM shared.account_products WHERE source IS NULL";
            async Task<string> Tick(Guid id) => (string)(await Scalar(connection,
                $"SELECT is_managed_service::text || '|' || coalesce(managed_service_type, '') FROM samsync.account_profiles WHERE account_id = '{id}'"))!;
            const string on = "true|SAM Intelligence", off = "false|";
            Assert.Equal(2L, await Scalar(connection, lines));
            Assert.Equal(1L, await Scalar(connection, $"SELECT count(*) FROM shared.renewal_products WHERE renewal_id = '{renewal}'"));
            Assert.Equal(on, await Tick(withRenewal));
            Assert.Equal(on, await Tick(without));   // no renewal counts as active

            // The renewal ends: by being marked expired, or by its date passing before the daily job runs
            await Execute(connection, $"UPDATE shared.account_renewals SET is_expired = true WHERE id = '{renewal}'");
            Assert.Equal(off, await Tick(withRenewal));
            await Execute(connection, $"UPDATE shared.account_renewals SET is_expired = false WHERE id = '{renewal}'");
            Assert.Equal(on, await Tick(withRenewal));
            await Execute(connection, $"""
                ALTER TABLE shared.account_renewals DISABLE TRIGGER account_renewals_managed_follows;
                UPDATE shared.account_renewals SET end_date = CURRENT_DATE - 2 WHERE id = '{renewal}';
                ALTER TABLE shared.account_renewals ENABLE TRIGGER account_renewals_managed_follows;
                """);
            Assert.Equal(on, await Tick(withRenewal));
            Assert.Equal(1, await Scalar(connection, "SELECT samsync.recompute_managed_services()"));
            Assert.Equal(off, await Tick(withRenewal));
            await Execute(connection, sql);   // an unticked customer stays so: nothing is added
            Assert.Equal(2L, await Scalar(connection, lines));

            // A direct write is put back
            await Execute(connection, $"UPDATE samsync.account_profiles SET is_managed_service = true WHERE account_id = '{withRenewal}'");
            Assert.Equal(off, await Tick(withRenewal));

            // The old renewal ends and a new one is written by anything at all: the line goes on it and the tick stays
            var (renewing, old, next) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var sam = $"(SELECT id FROM shared.products WHERE product_name = '{ProductCatalog.SamIntelligence}')";
            await Execute(connection, $"""
                INSERT INTO shared.accounts (id, name) VALUES ('{renewing}', 'Northwind');
                INSERT INTO shared.account_products (id, account_id, product_id) VALUES ('{renewing}', '{renewing}', {sam});
                INSERT INTO shared.account_renewals (id, account_id, start_date, end_date) VALUES ('{old}', '{renewing}', CURRENT_DATE - 400, CURRENT_DATE - 30);
                INSERT INTO shared.renewal_products (renewal_id, account_product_id) VALUES ('{old}', '{renewing}');
                """);
            Assert.Equal(off, await Tick(renewing));
            await Execute(connection, $"INSERT INTO shared.account_renewals (id, account_id, start_date, end_date) VALUES ('{next}', '{renewing}', CURRENT_DATE - 29, CURRENT_DATE + 300)");
            Assert.Equal(on, await Tick(renewing));

            // A connector's licence renewal doesn't take the line, however far ahead it ends
            await Execute(connection, $"INSERT INTO shared.account_renewals (account_id, start_date, end_date, source) VALUES ('{renewing}', CURRENT_DATE, CURRENT_DATE + 2000, 'connector')");
            Assert.Equal(2L, await Scalar(connection, $"SELECT count(*) FROM shared.renewal_products WHERE account_product_id = '{renewing}'"));

            // Ending the line, then adding a new one, through the repository
            var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options;
            async Task<T> Repo<T>(Func<PostgresSamSyncRepository, Task<T>> act)
            {
                await using var db = new SamSyncDbContext(options);
                return await act(new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null));
            }
            var line = (await Repo(r => r.GetAccountProductsAsync())).Single(p => p.AccountId == without.ToString());
            var ended = await Repo(r => r.EndAccountProductAsync(line.Id, "admin@example.test"));
            Assert.NotNull(ended.Product!.EndedAt);
            Assert.Equal(off, await Tick(without));
            await Repo(r => r.CreateAccountProductAsync(new AccountProduct { AccountId = without.ToString(), ProductName = ProductCatalog.SamIntelligence }, "admin@example.test"));
            Assert.Equal(on, await Tick(without));
            Assert.Equal(2, (await Repo(r => r.GetAccountProductsAsync())).Count(p => p.AccountId == without.ToString()));   // the old line is kept

            // Through Sync, whether or not the pre-ticked line is sent: linked once, and kept
            foreach (var (days, sent) in new[] { (600, new List<string> { renewing.ToString() }), (900, []) })
            {
                var made = await Repo(r => r.CreateRenewalAsync(new AccountRenewal
                {
                    AccountId = renewing.ToString(), ApplicableProductIds = sent,
                    StartDate = DateTime.Today.ToString("yyyy-MM-dd"), EndDate = DateTime.Today.AddDays(days).ToString("yyyy-MM-dd"),
                }, "admin@example.test"));
                Assert.Equal([renewing.ToString()], made.ApplicableProductIds);
                Assert.Equal(1L, await Scalar(connection, $"SELECT count(*) FROM shared.renewal_products WHERE renewal_id = '{made.Id}'"));
            }

            // An ended line is not carried forward
            await Execute(connection, $"UPDATE shared.account_products SET ended_at = now() WHERE id = '{renewing}'");
            await Execute(connection, $"INSERT INTO shared.account_renewals (account_id, start_date, end_date) VALUES ('{renewing}', CURRENT_DATE, CURRENT_DATE + 1200)");
            Assert.Equal(off, await Tick(renewing));
            Assert.Equal(4L, await Scalar(connection, $"SELECT count(*) FROM shared.renewal_products WHERE account_product_id = '{renewing}'"));

            var report = await Repo(r => DataQuality.ReadAsync(r, default));
            Assert.Equal("Fabrikam", Assert.Single(report.Checks.Single(c => c.Key == "managed-no-renewal").Items).Name);
            Assert.True((long)(await Scalar(connection, $"SELECT count(*) FROM shared.audit_log WHERE action = 'ManagedServiceChanged' AND entity_id = '{without}'"))! >= 2);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql) => await Scalar(connectionString, sql);

    private static async Task<object?> Scalar(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }
}
