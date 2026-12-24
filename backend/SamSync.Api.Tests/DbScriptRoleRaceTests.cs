using System.Text.RegularExpressions;
using Npgsql;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #514: roles belong to the whole server, so two runs of the db scripts at once (parallel tests, two test assemblies,
/// live and demo) can both see a role missing and both create it; the second used to fail with 23505 on pg_authid_rolname_index.
/// Every role-creating block of the db scripts runs here from two connections on two databases, with the second forced to
/// create the same roles while the first still holds them uncommitted. Fresh role names, so the race is real every run.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class DbScriptRoleRaceTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Two_runs_creating_the_same_roles_at_once_both_succeed()
    {
        var prefix = $"t514{Guid.NewGuid():N}"[..12] + "_";
        var names = new[] { $"samsync_test_{Guid.NewGuid():N}", $"samsync_test_{Guid.NewGuid():N}" };
        string Connection(string name) => new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
        var scripts = Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
            .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
            .Order(StringComparer.Ordinal).ToList();
        // Each script's DO blocks that create a role, with the role names made unique to this run
        var roleBlocks = string.Join("\n", scripts
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"^DO \$\$.*?^\$\$;", RegexOptions.Singleline | RegexOptions.Multiline))
            .Select(m => m.Value).Where(b => b.Contains("CREATE ROLE"))
            .Select(b => Regex.Replace(b, @"\b(role|app)_", prefix + "$1_")));
        Assert.Equal(7, Regex.Matches(roleBlocks, "CREATE ROLE").Count);
        try
        {
            foreach (var name in names)
            {
                await Execute(Server, $"CREATE DATABASE {name}");
                foreach (var script in scripts) await Execute(Connection(name), await File.ReadAllTextAsync(script));
            }

            await using var first = new NpgsqlConnection(Connection(names[0]));
            await first.OpenAsync();
            await using var tx = await first.BeginTransactionAsync();
            await using (var cmd = new NpgsqlCommand(roleBlocks, first, tx)) await cmd.ExecuteNonQueryAsync();

            await using var second = new NpgsqlConnection(Connection(names[1]));
            await second.OpenAsync();
            var running = Task.Run(async () =>
            {
                await using var cmd = new NpgsqlCommand(roleBlocks, second);
                await cmd.ExecuteNonQueryAsync();
            });
            // The second run passed the "does it exist" check and now waits on the first one's uncommitted role
            await using (var watch = new NpgsqlConnection(Connection(names[0])))
            {
                await watch.OpenAsync();
                for (var i = 0; ; i++)
                {
                    Assert.False(running.IsCompleted, "the second run finished without waiting on the first");
                    await using var cmd = new NpgsqlCommand($"SELECT count(*) FROM pg_locks WHERE pid = {second.ProcessID} AND NOT granted", watch);
                    if ((long)(await cmd.ExecuteScalarAsync())! > 0) break;
                    Assert.True(i < 200, "the second run never waited on the first");
                    await Task.Delay(50);
                }
            }
            await tx.CommitAsync();
            await running;

            await using var check = new NpgsqlCommand($"SELECT count(*) FROM pg_roles WHERE rolname LIKE '{prefix}%'", first);
            Assert.Equal(13L, await check.ExecuteScalarAsync());
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            foreach (var name in names) await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
            await Execute(Server, $"""
                DO $$ DECLARE r text; BEGIN
                    FOR r IN SELECT rolname FROM pg_roles WHERE rolname LIKE '{prefix}%' ORDER BY rolname LIKE '{prefix}app%' DESC LOOP
                        EXECUTE format('DROP ROLE %I', r);
                    END LOOP;
                END $$;
                """);
        }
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
