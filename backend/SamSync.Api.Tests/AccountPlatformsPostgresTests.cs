using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>db/161 on a real database: the migration, the copy of the main platform and saving through the repository.</summary>
[Collection("Real PostgreSQL")]
public sealed class AccountPlatformsPostgresTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Existing_platforms_become_main_and_the_table_follows_every_save()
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
            var platforms = scripts.Single(f => f.EndsWith("161_account_platforms.sql", StringComparison.Ordinal));
            foreach (var script in scripts.Where(f => string.CompareOrdinal(f, platforms) < 0)) await Execute(connection, await File.ReadAllTextAsync(script));

            // A customer from before the script
            var id = Guid.NewGuid();
            await Execute(connection, $"""
                INSERT INTO shared.accounts (id, name) VALUES ('{id}', 'Contoso');
                INSERT INTO samsync.account_profiles (account_id, platform_lookup_id, platform_location_lookup_id)
                SELECT '{id}', p.id, l.id FROM samsync.lookup_catalog p, samsync.lookup_catalog l
                 WHERE p.category = 'Platform' AND p.display_name = 'Snow Atlas' AND l.category = 'PlatformLocation' AND l.display_name = 'UK South';
                """);
            await Execute(connection, await File.ReadAllTextAsync(platforms));
            await Execute(connection, await File.ReadAllTextAsync(platforms));   // safe to run again

            var options = new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options;
            async Task<string> Rows()
            {
                await using var read = new SamSyncDbContext(options);
                var rows = await read.AccountPlatforms.Where(x => x.AccountId == id).ToListAsync();
                return string.Join("; ", rows.OrderByDescending(r => r.IsMain).ThenBy(r => r.Platform).Select(r => $"{r.Platform}:{r.Location}{(r.IsMain ? "*" : "")}"));
            }
            async Task<Account> Save(Action<Account> change)
            {
                await using var db = new SamSyncDbContext(options);
                var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
                var account = (await repo.GetAccountsAsync()).Single(a => a.Id == id.ToString());
                change(account);
                return (await repo.UpdateAccountAsync(account.Id, account, "admin@example.test"))!;
            }

            Assert.Equal("Snow Atlas:UK South*", await Rows());
            await Save(a => a.Platforms!.Add(new("Dex", "", false)));
            Assert.Equal("Snow Atlas:UK South*; Dex:", await Rows());

            // Swap which one is main
            var saved = await Save(a => (a.Platform, a.PlatformLocation, a.Platforms) = ("Dex", "", [new("Snow Atlas", "UK South", false), new("Dex", "", true)]));
            Assert.Equal("Dex:*; Snow Atlas:UK South", await Rows());
            Assert.Equal([new("Dex", "", true), new AccountPlatform("Snow Atlas", "UK South", false)], saved.Platforms!);

            // Only the single field changed, to one that was already listed: it replaces the main one, listed once
            await Save(a => (a.Platform, a.PlatformLocation) = ("Snow Atlas", "UK South"));
            Assert.Equal("Snow Atlas:UK South*", await Rows());

            // Whatever writes the profile's columns, the main row follows
            await Execute(connection, $"UPDATE samsync.account_profiles SET platform_lookup_id = NULL, platform_location_lookup_id = NULL WHERE account_id = '{id}'");
            Assert.Equal("", await Rows());

            await using var check = new SamSyncDbContext(options);
            Assert.True(await check.AuditLogs.AnyAsync(a => a.Action == "AccountPlatformsChanged" && a.EntityId == id));
            var twoMains = $"INSERT INTO samsync.account_platforms (account_id, platform, is_main) VALUES ('{id}', 'Dex', true), ('{id}', 'Zluri', true)";
            await Assert.ThrowsAsync<PostgresException>(() => Execute(connection, twoMains));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
