using Admin.Api.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>
/// Issue #500: saving the ServiceNow code table opens its own transaction, which Npgsql's retrying execution strategy refuses
/// unless it runs inside the strategy. Runs on the real PostgreSQL that SAMSYNC_TEST_PG names (CI sets it).
/// </summary>
public sealed class ServiceNowCodesPostgresTests
{
    [Fact]
    public async Task Saving_the_code_table_twice_replaces_it_on_real_postgres()
    {
        var name = $"snowcodes_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared; CREATE SCHEMA platform;
                CREATE TABLE platform.servicenow_code_mappings (field text NOT NULL, label text NOT NULL, code text NOT NULL, PRIMARY KEY (field, label));
                CREATE TABLE shared.audit_log (id uuid PRIMARY KEY, actor_user_id uuid, source_app text NOT NULL, action text NOT NULL,
                    entity_schema text NOT NULL, entity_table text NOT NULL, entity_id uuid, diff_json jsonb NOT NULL, occurred_at timestamptz NOT NULL);
                """);

            var services = new ServiceCollection();
            services.AddDbContext<PlatformDbContext>(o => o.UseSharedPostgres(connection));
            await using var provider = services.BuildServiceProvider();

            async Task<IActionResult> Save(params (string Field, string Label, string Code)[] rows)
            {
                using var scope = provider.CreateScope();
                var controller = new ServiceNowCodesController(scope.ServiceProvider) { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
                return await controller.Set(new([.. rows.Select(r => new ServiceNowCodeMapping { Field = r.Field, Label = r.Label, Code = r.Code })]), default);
            }

            Assert.IsType<OkObjectResult>(await Save(("state", "New", "1"), ("priority", "High", "2")));
            // The same key removed and added again in one save
            Assert.IsType<OkObjectResult>(await Save(("state", "New", "10")));

            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            var saved = Assert.Single(await db.ServiceNowCodeMappings.ToListAsync());
            Assert.Equal(("state", "New", "10"), (saved.Field, saved.Label, saved.Code));
            Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "ServiceNowCodesChanged"));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(TestEnvironment.Postgres, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
