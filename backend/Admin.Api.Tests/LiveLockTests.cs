using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Issue #784: demo is the default, live is unlocked with a password, and the live parts of the console are locked until then.</summary>
public sealed partial class LiveLockTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // Every Admin route group. A new route must be put in one of these lists, or the test fails
    private static readonly string[] Locked =
    [
        "api/bulk-import", "api/connections", "api/servicenow-codes", "api/server-monitor",
        "api/document-studio/accounts", "api/document-studio/history", "api/document-studio/snapshots/{snapshotId}/pdf",
        "api/users/{id}/export", "api/automation/rules/test-run",
    ];
    // Locked only for the live database, or when the request names a live record
    private static readonly string[] Conditional = ["api/database", "api/document-studio/templates/{id}/preview", "api/document-studio/templates/{id}/test-pdf"];
    private static readonly string[] Open =
    [
        "api/account-managers", "api/ai-summaries", "api/api-clients", "api/audit", "api/auth", "api/automation", "api/sla-policies",
        "api/project-templates", "api/playbooks", "api/data-mode", "api/document-studio", "api/email-templates", "api/health",
        "api/health-score", "api/hooks/automation", "api/notification-outbox", "api/option-lists", "api/pages", "api/retention",
        "api/scheduled-jobs", "api/sow-approval", "api/users", "api/{**slug}", "{*path:nonfile}",
    ];

    [GeneratedRegex(@":[^}]+}")]
    private static partial Regex Constraint();

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();

    private static bool Under(string route, string group) => route == group || route.StartsWith(group + "/", StringComparison.Ordinal);

    private WebApplicationFactory<Program> App(Action<IServiceCollection> database) => factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=fake_db;Username=fake;Password=fake;Timeout=2");
        builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
        builder.UseSetting("AUTO_ENGINE_URL", "");
        builder.ConfigureTestServices(services =>
        {
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList()) services.Remove(d);
            database(services);
            services.AddTransient<AdminHandler>();
            services.PostConfigure<AuthenticationOptions>(o =>
            {
                if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(AdminHandler);
            });
        });
    });

    private static Action<IServiceCollection> Replace(Action<DbContextOptionsBuilder> use) => services =>
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(SamSyncDbContext)
                     || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(SamSyncDbContext)))).ToList())
            services.Remove(d);
        services.AddDbContext<SamSyncDbContext>(use);
    };

    private static List<(string Method, string Route)> Endpoints(WebApplicationFactory<Program> app)
        => [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => (m, e.RoutePattern.RawText!.TrimStart('/').TrimEnd('/'))))
            .Distinct()];

    private static HttpRequestMessage Request(string method, string route)
    {
        var path = "/" + Parameter().Replace(Constraint().Replace(route, "}"), Guid.Empty.ToString());
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        // The import's preview and apply take a file: a JSON body never reaches them
        if (route is "api/bulk-import/preview" or "api/bulk-import/apply")
            request.Content = new MultipartFormDataContent { { new StringContent("Customers"), "recordType" } };
        else if (method != "GET") request.Content = JsonContent.Create(new { });
        return request;
    }

    [Fact]
    public async Task Every_locked_route_answers_423_on_demo_in_any_casing_and_works_on_live_and_the_rest_stay_open()
    {
        var name = $"lock-{Guid.NewGuid():N}";
        await using var app = App(Replace(o => o.UseInMemoryDatabase(name)));
        var client = app.CreateBrowserClient();
        var routes = Endpoints(app).Where(e => e.Route.StartsWith("api/", StringComparison.Ordinal)).ToList();
        string Kind((string Method, string Route) e)
        {
            var route = Constraint().Replace(e.Route, "}");
            if (Conditional.Any(g => Under(route, g))) return "conditional";
            if (Locked.Any(g => Under(route, g))) return "locked";
            return Open.Any(g => Under(route, g)) ? "open" : "unlisted";
        }
        Assert.Empty(routes.Where(e => Kind(e) == "unlisted").Select(e => $"{e.Method} {e.Route}"));
        var locked = routes.Where(e => Kind(e) == "locked").ToList();
        Assert.All(Locked, g => Assert.Contains(locked, e => Under(Constraint().Replace(e.Route, "}"), g)));

        async Task<List<string>> Answers423(IEnumerable<(string Method, string Route)> endpoints, bool upperAndSlash = false)
        {
            var refused = new List<string>();
            foreach (var (method, route) in endpoints)
            {
                using var request = Request(method, route);
                if (upperAndSlash) request.RequestUri = new Uri(request.RequestUri!.OriginalString.ToUpperInvariant() + "/", UriKind.Relative);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                if (response.StatusCode == HttpStatusCode.Locked) refused.Add($"{method} {route}");
            }
            return refused;
        }

        void Switch(string mode)
        {
            using var scope = app.Services.CreateScope();
            LiveData.Switch(scope.ServiceProvider.GetRequiredService<SamSyncDbContext>(), mode);
        }

        // No row yet, then demo, then anything that isn't 'live'
        foreach (var mode in new[] { null, "demo", "rubbish" })
        {
            if (mode is not null) Switch(mode);
            var expected = locked.Select(e => $"{e.Method} {e.Route}").ToList();
            Assert.Equal(expected, await Answers423(locked));
            Assert.Equal(expected, await Answers423(locked, upperAndSlash: true));
        }
        var body = await client.GetFromJsonAsync<JsonObject>("/api/data-mode");
        Assert.Equal("unset", (string?)body!["mode"]);
        Switch("demo");
        var refusal = await client.GetAsync("/api/connections");
        var json = await refusal.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(("Live data is locked. Unlock it in Settings first.", "live_locked"), ((string?)json!["error"], (string?)json["code"]));
        // Signing out would end the sweep
        Assert.Empty(await Answers423(routes.Where(e => Kind(e) == "open" && !e.Route.StartsWith("api/auth/", StringComparison.Ordinal))));

        // The database explorer: live is locked, the demo database isn't
        Assert.Equal(HttpStatusCode.Locked, (await client.GetAsync("/api/database")).StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await client.GetAsync("/api/database/rows?db=LIVE&schema=shared&table=users")).StatusCode);
        Assert.NotEqual(HttpStatusCode.Locked, (await client.GetAsync("/api/database?db=demo")).StatusCode);
        // Document Studio: a preview naming a live customer or document is locked, a sample one isn't
        foreach (var path in new[] { "preview", "test-pdf" })
        {
            var url = $"/api/document-studio/templates/{Guid.NewGuid()}/{path}";
            Assert.Equal(HttpStatusCode.Locked, (await client.PostAsJsonAsync(url, new { accountId = Guid.NewGuid() })).StatusCode);
            Assert.Equal(HttpStatusCode.Locked, (await client.PostAsJsonAsync(url, new { documentId = Guid.NewGuid() })).StatusCode);
            Assert.NotEqual(HttpStatusCode.Locked, (await client.PostAsJsonAsync(url, new { })).StatusCode);
        }

        Switch("live");
        Assert.Empty(await Answers423(routes.Where(e => Kind(e) != "open")));
        Assert.Empty(await Answers423(locked, upperAndSlash: true));
    }

    [Fact]
    public async Task An_unreadable_switch_is_locked()
    {
        await using var app = App(_ => { });
        var client = app.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.Locked, (await client.GetAsync("/api/connections")).StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await client.GetAsync("/api/server-monitor/updates")).StatusCode);
    }

    private static string NewPassword() => $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(12))}";

    [Fact]
    public async Task Unlocking_needs_the_password_five_wrong_ones_wait_and_nothing_records_it()
    {
        await OnRealDatabase(async (connection, _) =>
        {
            await using var app = App(Replace(o => o.UseSharedPostgres(connection)));
            var client = app.CreateBrowserClient();
            var seen = new List<string>();
            async Task<(HttpStatusCode Status, JsonObject Body, HttpResponseMessage Response)> Put(string url, object payload)
            {
                var response = await client.PutAsJsonAsync(url, payload);
                var text = await response.Content.ReadAsStringAsync();
                seen.Add(text);
                return (response.StatusCode, (JsonObject)JsonNode.Parse(text)!, response);
            }
            Task<(HttpStatusCode Status, JsonObject Body, HttpResponseMessage Response)> Unlock(string? password)
                => Put("/api/data-mode", new { mode = "live", password });
            async Task<string> Mode() => (string)(await client.GetFromJsonAsync<JsonObject>("/api/data-mode"))!["mode"]!;

            // Rule 3: no password yet
            var none = await Unlock(NewPassword());
            Assert.Equal((HttpStatusCode.Conflict, "Set an unlock password first."), (none.Status, (string?)none.Body["error"]));
            Assert.False((bool)(await client.GetFromJsonAsync<JsonObject>("/api/data-mode"))!["passwordSet"]!);

            // Rule 4: the first needs no current one, later ones do, and neither moves the switch
            var first = NewPassword();
            var second = NewPassword();
            Assert.Equal(HttpStatusCode.BadRequest, (await Put("/api/data-mode/password", new { next = "short" })).Status);
            Assert.Equal(HttpStatusCode.OK, (await Put("/api/data-mode/password", new { next = first })).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await Put("/api/data-mode/password", new { next = second })).Status);
            Assert.Equal(HttpStatusCode.OK, (await Put("/api/data-mode/password", new { current = first, next = second })).Status);
            Assert.Equal("demo", await Mode());

            // Rule 2: the right one unlocks, locking needs none
            var wrong = await Unlock(first);
            Assert.Equal((HttpStatusCode.Forbidden, "That's not the unlock password."), (wrong.Status, (string?)wrong.Body["error"]));
            Assert.Equal(HttpStatusCode.Forbidden, (await Unlock(null)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await Unlock(new string('x', 5000))).Status);
            Assert.Equal("demo", await Mode());
            Assert.Equal(HttpStatusCode.OK, (await Unlock(second)).Status);
            Assert.Equal("live", await Mode());
            Assert.Equal(HttpStatusCode.OK, (await Put("/api/data-mode", new { mode = "demo" })).Status);
            Assert.Equal("demo", await Mode());

            // Rule 5: the right one reset the count; wrong `current` counts too; the count outlives the app
            for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Forbidden, (await Unlock(first)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await Put("/api/data-mode/password", new { current = first, next = NewPassword() })).Status);
            await using var restarted = App(Replace(o => o.UseSharedPostgres(connection)));
            var again = restarted.CreateBrowserClient();
            Assert.Equal(HttpStatusCode.Forbidden, (await again.PutAsJsonAsync("/api/data-mode", new { mode = "live", password = first })).StatusCode);

            var waiting = await Unlock(second);
            Assert.Equal((HttpStatusCode.TooManyRequests, "Too many wrong passwords. Try again in 15 minutes."), (waiting.Status, (string?)waiting.Body["error"]));
            Assert.InRange(int.Parse(waiting.Response.Headers.GetValues("Retry-After").Single()), 890, 900);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await Put("/api/data-mode/password", new { current = second, next = NewPassword() })).Status);
            Assert.Equal("demo", await Mode());
            await Execute(connection, "UPDATE platform.live_lock SET refused_until = now() - interval '1 second'");
            Assert.Equal(HttpStatusCode.OK, (await Unlock(second)).Status);

            // Tries made at the same moment are each counted: exactly five are judged, the rest wait
            var burst = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => client.PutAsJsonAsync("/api/data-mode", new { mode = "live", password = first })));
            Assert.Equal((5, 7), (burst.Count(r => r.StatusCode == HttpStatusCode.Forbidden), burst.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests)));

            // Forgotten: the row is deleted and any Admin sets a new one
            await Execute(connection, "DELETE FROM platform.live_lock");
            var third = NewPassword();
            Assert.Equal(HttpStatusCode.OK, (await Put("/api/data-mode/password", new { next = third })).Status);

            // Rule 6
            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            var audits = await db.AuditLogs.ToListAsync();
            foreach (var action in new[] { "LiveUnlocked", "LiveLocked", "LiveUnlockRefused", "UnlockPasswordChanged" })
                Assert.Contains(audits, a => a.Action == action && a.ActorUserId == AdminDemoAuthHandler.DemoAdminId && a.OccurredAt > DateTimeOffset.UtcNow.AddMinutes(-5));
            var everything = string.Join('\n', audits.Select(a => a.DiffJson).Concat(seen));
            foreach (var secret in new[] { first, second, third, "pbkdf2" })
                Assert.DoesNotContain(secret, everything);

            // The explorer never shows what is in the lock table
            Assert.Equal(HttpStatusCode.OK, (await Put("/api/data-mode", new { mode = "live", password = third })).Status);
            var rows = await client.GetStringAsync("/api/database/rows?schema=platform&table=live_lock");
            Assert.DoesNotContain("pbkdf2", rows);
            var table = (await client.GetFromJsonAsync<JsonObject>("/api/database"))!["tables"]!.AsArray()
                .Single(t => (string?)t!["name"] == "live_lock")!;
            Assert.All(table["columns"]!.AsArray(), c => Assert.True((bool)c!["hidden"]!));
        });
    }

    [Fact]
    public async Task Script_171_sets_demo_once_and_only_the_admin_login_can_read_the_lock()
    {
        await OnRealDatabase(async (connection, script) =>
        {
            async Task<string> Mode() => (string)(await Scalar(connection, "SELECT value FROM shared.app_settings WHERE key = 'data_mode'"))!;

            // Fresh: OnRealDatabase ran it with everything else
            Assert.Equal("demo", await Mode());
            // A database at 170 that was showing live
            await Execute(connection, "DROP TABLE platform.live_lock; UPDATE shared.app_settings SET value = 'live' WHERE key = 'data_mode'");
            await Execute(connection, script);
            Assert.Equal("demo", await Mode());
            // Rerun after someone unlocked
            await Execute(connection, "UPDATE shared.app_settings SET value = 'live' WHERE key = 'data_mode'");
            await Execute(connection, script);
            Assert.Equal("live", await Mode());

            var readers = (string)(await Scalar(connection,
                """
                SELECT coalesce(string_agg(rolname || ':' || concat_ws(',',
                           CASE WHEN has_table_privilege(oid, 'platform.live_lock', 'SELECT') THEN 'S' END,
                           CASE WHEN has_table_privilege(oid, 'platform.live_lock', 'INSERT') THEN 'I' END,
                           CASE WHEN has_table_privilege(oid, 'platform.live_lock', 'UPDATE') THEN 'U' END,
                           CASE WHEN has_table_privilege(oid, 'platform.live_lock', 'DELETE') THEN 'D' END), ' ' ORDER BY rolname), '')
                  FROM pg_roles
                 WHERE rolname LIKE 'role\_%' AND has_table_privilege(oid, 'platform.live_lock', 'SELECT,INSERT,UPDATE,DELETE')
                """))!;
            Assert.Equal("role_admin_api:S,I,U", readers);
        });
    }

    private static async Task OnRealDatabase(Func<string, string, Task> test)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "SamSync.sln"))) root = root.Parent;
        var name = $"livelock_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(TestEnvironment.Postgres) { Database = name, Pooling = false }.ConnectionString;
        await Execute(TestEnvironment.Postgres, $"CREATE DATABASE {name}");
        try
        {
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            var scripts = Directory.GetFiles(Path.Combine(root!.FullName, "db"), "*.sql")
                .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f))).Order(StringComparer.Ordinal).ToList();
            foreach (var file in scripts) await Execute(connection, await File.ReadAllTextAsync(file));
            await using (var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options))
            {
                db.Users.Add(new SharedUser { Id = AdminDemoAuthHandler.DemoAdminId, FullName = "Test Admin", Email = "admin@example.com", AppRole = "Admin" });
                await db.SaveChangesAsync();
            }
            await test(connection, await File.ReadAllTextAsync(scripts.Single(f => Path.GetFileName(f) == "171_live_lock.sql")));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(TestEnvironment.Postgres, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task<object?> Scalar(string connection, string sql)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    private static Task Execute(string connection, string sql) => Scalar(connection, sql);

    private sealed class AdminHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, AdminDemoAuthHandler.DemoAdminId.ToString()),
                new Claim(ClaimTypes.Name, "Test Admin"),
                new Claim(ClaimTypes.Role, "Admin"),
            ], AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
