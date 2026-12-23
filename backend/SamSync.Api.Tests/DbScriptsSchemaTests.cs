using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Code audit item 13: the apps no longer create their own tables at startup, so the numbered db/ scripts alone must give
/// every table and column the apps map. Runs where SAMSYNC_TEST_PG names a throwaway server (CI does); without it this
/// passes having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class DbScriptsSchemaTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Db_scripts_alone_create_every_table_and_column_the_apps_map()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            // The same scripts, in the same order, as db/apply-db.ps1 runs on a live database
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
                .Order(StringComparer.Ordinal);
            foreach (var script in scripts)
            {
                await Execute(connection, await File.ReadAllTextAsync(script));
            }

            var missing = new List<string>();
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();
            await using var platform = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await using var orbit = OrbitDbContext.On(platform);
            foreach (var model in new DbContext[] { platform, orbit })
            {
                foreach (var entity in model.Model.GetEntityTypes().Where(e => e.GetTableName() is not null && e.GetViewName() is null))
                {
                    var table = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
                    var columns = entity.GetProperties().Select(p => p.GetColumnName(table)).Where(c => c is not null).Distinct();
                    var sql = $"SELECT {string.Join(", ", columns.Select(c => $"\"{c}\""))} FROM \"{entity.GetSchema() ?? "public"}\".\"{entity.GetTableName()}\" LIMIT 0";
                    try
                    {
                        await using var cmd = new NpgsqlCommand(sql, conn);
                        await cmd.ExecuteNonQueryAsync();
                    }
                    catch (PostgresException ex)
                    {
                        missing.Add($"{entity.GetSchema()}.{entity.GetTableName()}: {ex.MessageText}");
                    }
                }
            }
            Assert.Empty(missing);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    // psql reads a leading byte-order mark as text and fails on the script's first statement
    [Fact]
    public void No_db_script_starts_with_a_byte_order_mark()
    {
        var withBom = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql", SearchOption.AllDirectories)
            .Where(f => File.ReadAllBytes(f) is [0xEF, 0xBB, 0xBF, ..])
            .Select(Path.GetFileName);
        Assert.Empty(withBom);
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
