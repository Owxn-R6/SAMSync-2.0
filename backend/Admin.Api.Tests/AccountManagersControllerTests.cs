using System.Security.Claims;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSyncOrbit.SharedData;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>
/// Issue #489: the admin console's merge of two account manager spellings, on the real db scripts. Runs where SAMSYNC_TEST_PG
/// names a throwaway server (CI does).
/// </summary>
public sealed class AccountManagersControllerTests
{
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Merge_changes_the_customers_lists_the_kept_name_and_is_audited()
    {
        var name = $"am_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            // Only the tables it touches: the full db scripts create server-wide roles, which races the other test projects
            await Execute(connection, """
                CREATE SCHEMA shared;
                CREATE TABLE shared.accounts (name text PRIMARY KEY, account_manager text, archived_at timestamptz,
                    account_manager_set_locally_at timestamptz, updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid);
                CREATE TABLE shared.audit_log (id uuid PRIMARY KEY, actor_user_id uuid, source_app text NOT NULL, action text NOT NULL,
                    entity_schema text NOT NULL, entity_table text NOT NULL, entity_id uuid, diff_json jsonb NOT NULL, occurred_at timestamptz NOT NULL);
                """);
            await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "099_account_managers.sql")));
            await Execute(connection, "INSERT INTO shared.accounts (name, account_manager) VALUES ('A', 'Jon Smith'), ('B', 'John Smith'), ('C', 'Sam Lee')");

            var services = new ServiceCollection().AddDbContext<PlatformDbContext>(o => o.UseSharedPostgres(connection)).BuildServiceProvider();
            var controller = new AccountManagersController(services)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(new ClaimsIdentity()) } },
            };

            Assert.IsType<BadRequestObjectResult>(await controller.Merge(new("Jon Smith", " "), default));
            Assert.IsType<OkObjectResult>(await controller.Merge(new("jon smith", "John Smith"), default));

            Assert.Equal("John Smith|John Smith|Sam Lee", await Scalar(connection, "SELECT string_agg(account_manager, '|' ORDER BY name) FROM shared.accounts"));
            Assert.Equal("John Smith|Sam Lee", await Scalar(connection, "SELECT string_agg(name, '|' ORDER BY name_key) FROM shared.account_managers"));
            Assert.Equal("1", await Scalar(connection, "SELECT count(*) FROM shared.audit_log WHERE action = 'AccountManagersMerged'"));
            var list = Assert.IsType<OkObjectResult>(await controller.Get(default));
            Assert.Contains("{\"Name\":\"John Smith\",\"Customers\":2}", System.Text.Json.JsonSerializer.Serialize(list.Value));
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

    private static async Task<string> Scalar(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
