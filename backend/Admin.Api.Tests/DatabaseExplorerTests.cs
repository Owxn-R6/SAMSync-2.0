using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using SamSyncOrbit.SharedData;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #441: the database explorer is admin-only, reads only catalog-listed tables, hides secret-like columns and never writes.</summary>
public sealed class DatabaseExplorerTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");
    private static string _role = "Admin";

    private HttpClient Client(string role)
    {
        _role = role;
        var name = $"dbx-{Guid.NewGuid():N}";
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) || d.ServiceType == typeof(PlatformDbContext)
                             || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(PlatformDbContext)))).ToList())
                    services.Remove(d);
                services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(name));
                services.AddTransient<RoleAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(RoleAuthHandler);
                });
            });
        }).CreateBrowserClient();
    }

    [Theory]
    [InlineData("Lead")]
    [InlineData("Consultant")]
    [InlineData("Support")]
    [InlineData("CJT")]
    [InlineData("ReadOnly")]
    public async Task Only_admins_can_see_the_structure_or_preview_rows(string role)
    {
        var client = Client(role);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/database")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/database/rows?schema=shared&table=users")).StatusCode);
    }

    [Fact]
    public async Task Admin_gets_a_clear_refusal_without_postgres_or_with_an_unknown_database()
    {
        var client = Client("Admin");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/database?db=staging")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync("/api/database")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync("/api/database/rows?db=demo&schema=shared&table=users")).StatusCode);
    }

    [Theory]
    [InlineData("password_hash")]
    [InlineData("secret_prefix")]
    [InlineData("AccessToken")]
    [InlineData("api_key")]
    [InlineData("credential_ref")]
    [InlineData("connection_string")]
    [InlineData("ciphertext")]
    [InlineData("key_vault_secret_ref")]
    public void Secret_like_columns_are_hidden(string column) => Assert.True(DatabaseCatalog.IsSecretLike(column));

    [Theory]
    [InlineData("name")]
    [InlineData("email")]
    [InlineData("created_at")]
    public void Ordinary_columns_are_shown(string column) => Assert.False(DatabaseCatalog.IsSecretLike(column));

    [Theory]
    [InlineData("shared", "users; DROP TABLE shared.users")]
    [InlineData("shared", "Users")]
    [InlineData("shared\".\"users", "users")]
    [InlineData(null, "users")]
    [InlineData("pg_catalog", "pg_authid")]
    public void Only_an_exact_catalog_table_is_found(string? schema, string table)
    {
        var tables = new[] { new DbTable(1, "shared", "users", null, 0, 0, "owner") };
        Assert.Null(DatabaseCatalog.Find(tables, schema, table));
        Assert.Same(tables[0], DatabaseCatalog.Find(tables, "shared", "users"));
    }

    [Fact]
    public void Preview_sql_quotes_catalog_names_leaves_out_hidden_columns_and_is_capped()
    {
        var table = new DbTable(1, "odd\"schema", "t", null, 0, 0, "owner");
        table.Columns.Add(new DbColumn("id", "uuid", false, null, false));
        table.Columns.Add(new DbColumn("password_hash", "text", true, null, true));
        Assert.Equal("SELECT \"id\"::text FROM \"odd\"\"schema\".\"t\" LIMIT 25", DatabaseCatalog.PreviewSql(table));
    }

    [Fact]
    public async Task Reads_structure_previews_rows_and_refuses_writes_on_real_postgres()
    {
        if (Server is null) { Assert.Null(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")); return; }
        var name = $"dbx_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared;
                CREATE ROLE dbx_reader_test NOLOGIN;
                CREATE TABLE shared.accounts (id int PRIMARY KEY, name text NOT NULL);
                CREATE TABLE shared."we""ird" (id int PRIMARY KEY, account_id int REFERENCES shared.accounts(id), password_hash text, api_key text, note text DEFAULT 'x');
                CREATE INDEX ix_weird_account ON shared."we""ird" (account_id);
                GRANT SELECT ON shared.accounts TO dbx_reader_test;
                GRANT UPDATE (name) ON shared.accounts TO dbx_reader_test;
                INSERT INTO shared.accounts SELECT g, 'Example ' || g FROM generate_series(1, 30) g;
                INSERT INTO shared."we""ird" VALUES (1, 1, 'not-a-real-hash', 'not-a-real-key', 'hello');
                """);
            await using var conn = new NpgsqlConnection(connection);
            await conn.OpenAsync();

            var tables = await DatabaseCatalog.RunReadOnlyAsync(conn, c => DatabaseCatalog.ReadAsync(c, default), default);
            var accounts = DatabaseCatalog.Find(tables, "shared", "accounts")!;
            var weird = DatabaseCatalog.Find(tables, "shared", "we\"ird")!;
            Assert.Equal(["id"], accounts.PrimaryKey);
            var login = await DatabaseCatalog.ConnectedAsAsync(conn, default);
            Assert.Equal(new NpgsqlConnectionStringBuilder(Server).Username, login.Role);
            await Execute(connection, "CREATE ROLE dbx_plain_test NOLOGIN; GRANT dbx_plain_test TO CURRENT_USER");
            await using (var setRole = new NpgsqlCommand("SET ROLE dbx_plain_test", conn)) await setRole.ExecuteNonQueryAsync();
            Assert.Equal(new DbLogin("dbx_plain_test", false), await DatabaseCatalog.ConnectedAsAsync(conn, default));
            await using (var reset = new NpgsqlCommand("RESET ROLE", conn)) await reset.ExecuteNonQueryAsync();
            var grant = accounts.Grants.Single(g => g.Role == "dbx_reader_test");
            Assert.Contains("SELECT", grant.Privileges);
            Assert.Contains("UPDATE (name)", grant.Privileges);
            var fk = Assert.Single(weird.ForeignKeys);
            Assert.Equal(("shared", "accounts"), (fk.RefSchema, fk.RefTable));
            Assert.Equal(["account_id"], fk.Columns);
            Assert.Equal(["id"], fk.RefColumns);
            Assert.Contains(weird.Indexes, i => i.Name == "ix_weird_account");
            Assert.Equal(["password_hash", "api_key"], weird.Columns.Where(c => c.Hidden).Select(c => c.Name));
            Assert.Equal("'x'::text", weird.Columns.Single(c => c.Name == "note").Default);

            var preview = await DatabaseCatalog.RunReadOnlyAsync(conn, c => DatabaseCatalog.PreviewAsync(c, weird, default), default);
            Assert.Equal(["id", "account_id", "note"], preview.Columns);
            Assert.Equal(["password_hash", "api_key"], preview.HiddenColumns);
            Assert.Equal(["1", "1", "hello"], Assert.Single(preview.Rows).Select(v => v ?? ""));
            Assert.Equal(DatabaseCatalog.MaxPreviewRows, (await DatabaseCatalog.RunReadOnlyAsync(conn, c => DatabaseCatalog.PreviewAsync(c, accounts, default), default)).Rows.Count);

            var write = await Assert.ThrowsAsync<PostgresException>(() => DatabaseCatalog.RunReadOnlyAsync(conn, async c =>
            {
                await using var cmd = new NpgsqlCommand("INSERT INTO shared.accounts VALUES (99, 'x')", c);
                return await cmd.ExecuteNonQueryAsync();
            }, default));
            Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, write.SqlState);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
            await Execute(Server, "DROP ROLE IF EXISTS dbx_reader_test");
            await Execute(Server, "DROP ROLE IF EXISTS dbx_plain_test");
        }
    }

    private static async Task Execute(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class RoleAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Role, _role),
            ], AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
