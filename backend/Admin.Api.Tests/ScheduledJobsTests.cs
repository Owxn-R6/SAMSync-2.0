using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Controllers;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using SamSyncOrbit.SharedData;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>
/// Issue #565: the Scheduled jobs page. Only Admins see it or press Run now; each Run now is audited and reaches the job the way its
/// schedule does; a Run now while the job is running answers 409; and no error passes on another service's words. The database
/// parts run on real PostgreSQL with db/126, where SAMSYNC_TEST_PG names a throwaway server (CI does).
/// </summary>
public sealed class ScheduledJobsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly Guid AdminId = Guid.NewGuid();

    [Fact]
    public async Task Only_admins_can_see_the_jobs_or_run_one()
    {
        var client = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=5432;Database=fake_db;Username=fake;Password=fake");
            builder.UseSetting("AUTH_SIGNING_KEY", "test-signing-key-at-least-32-chars-0123456789");
            builder.ConfigureTestServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList()) services.Remove(d);
                services.AddTransient<LeadAuthHandler>();
                services.PostConfigure<AuthenticationOptions>(o =>
                {
                    if (o.SchemeMap.TryGetValue(AdminSignedCookieAuthHandler.SchemeName, out var scheme)) scheme.HandlerType = typeof(LeadAuthHandler);
                });
            });
        }).CreateBrowserClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/scheduled-jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/scheduled-jobs/{ScheduledJobState.OrbitStoredReadings}/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/scheduled-jobs/job:connector-poller/run", null)).StatusCode);
    }

    [Fact]
    public async Task Run_now_asks_audits_and_refuses_a_second_run_while_one_is_going()
    {
        await WithDatabaseAsync(async connection =>
        {
            var engine = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"Succeeded\"}") });
            var jobs = new FakeJobs();
            var (controller, db) = Controller(connection, engine, jobs);

            // ORBIT and Sync: an ask the app takes, once
            Assert.IsType<AcceptedResult>(await controller.Run(ScheduledJobState.OrbitStoredReadings, default));
            Assert.Equal(StatusCodes.Status409Conflict, Status(await controller.Run(ScheduledJobState.OrbitStoredReadings, default)));
            Assert.Equal(AdminId.ToString(), await Scalar(connection, "SELECT run_requested_by FROM platform.scheduled_job_state WHERE job_key = 'orbit.stored-readings'"));
            Assert.True(await ScheduledJobState.TakeRequestAsync(db, ScheduledJobState.OrbitStoredReadings, default));
            Assert.False(await ScheduledJobState.TakeRequestAsync(db, ScheduledJobState.OrbitStoredReadings, default));
            await ScheduledJobState.StartedAsync(db, ScheduledJobState.OrbitStoredReadings, default);
            Assert.Equal(StatusCodes.Status409Conflict, Status(await controller.Run(ScheduledJobState.OrbitStoredReadings, default)));   // running now
            await ScheduledJobState.FinishedAsync(db, ScheduledJobState.OrbitStoredReadings, false, "It failed.", default);
            Assert.IsType<AcceptedResult>(await controller.Run(ScheduledJobState.OrbitStoredReadings, default));
            Assert.IsType<AcceptedResult>(await controller.Run(ScheduledJobState.CalendarPlanning, default));

            // An automation rule: the engine's own Run now. A rule switched off isn't listed or run
            Guid rule = Guid.NewGuid(), off = Guid.NewGuid();
            await Execute(connection, $"""
                INSERT INTO platform.automation_rules (id, name, trigger_type, is_enabled, is_built_in, schedule_interval_minutes) VALUES
                    ('{rule}', 'Escalations', 'Schedule', true, true, 15), ('{off}', 'Old rule', 'Schedule', false, false, 60);
                """);
            Assert.IsType<OkObjectResult>(await controller.Run($"rule:{rule}", default));
            Assert.Equal($"/api/rules/{rule}/run", engine.Last!.AbsolutePath);
            Assert.IsType<NotFoundObjectResult>(await controller.Run($"rule:{off}", default));
            await Execute(connection, $"INSERT INTO platform.automation_job_runs (rule_id, status, started_at) VALUES ('{rule}', 'Running', now())");
            Assert.Equal(StatusCodes.Status409Conflict, Status(await controller.Run($"rule:{rule}", default)));

            // A Container Apps job: started in Azure, unless its newest run hasn't finished
            Assert.IsType<AcceptedResult>(await controller.Run("job:flexera-cases", default));
            Assert.Equal(["flexera-cases"], jobs.Started);
            jobs.Latest = new JobExecution(DateTimeOffset.UtcNow, null, "Running");
            Assert.Equal(StatusCodes.Status409Conflict, Status(await controller.Run("job:connector-poller", default)));
            Assert.Single(jobs.Started);
            Assert.IsType<NotFoundObjectResult>(await controller.Run("job:anything-else", default));

            // Every Run now that started something, and only those, is in the audit log, by who pressed it
            Assert.Equal("5", await Scalar(connection, $"SELECT count(*) FROM shared.audit_log WHERE action = '{ScheduledJobsController.AuditAction}' AND actor_user_id = '{AdminId}'"));

            // The list: what each job last did, with the failed run's own words, and the jobs a Run now can't reach here
            var list = Assert.IsType<List<ScheduledJobsController.JobView>>(Assert.IsType<OkObjectResult>(await controller.List(default)).Value);
            var orbit = list.Single(j => j.Key == ScheduledJobState.OrbitStoredReadings);
            Assert.Equal(("Failed", true), (orbit.LastResult, orbit.Running));   // the newest ask is still waiting
            Assert.Contains(list, j => j.Key == $"rule:{rule}" && j.Running && j.Schedule == "Every 15 minutes");
            Assert.DoesNotContain(list, j => j.Key == $"rule:{off}");
            Assert.True(list.Single(j => j.Key == "job:connector-poller").Running);
        });
    }

    [Fact]
    public async Task Errors_never_pass_on_what_another_service_said()
    {
        await WithDatabaseAsync(async connection =>
        {
            const string secret = "Contoso Ltd case CS0012345";
            var engine = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent($"{{\"error\":\"{secret}\"}}") });
            var jobs = new FakeJobs { Fail = new HttpRequestException(secret) };
            var (controller, _) = Controller(connection, engine, jobs);
            var rule = Guid.NewGuid();
            await Execute(connection, $"INSERT INTO platform.automation_rules (id, name, trigger_type, is_enabled, is_built_in, schedule_interval_minutes) VALUES ('{rule}', 'Digest', 'Schedule', true, true, 60)");

            foreach (var key in new[] { $"rule:{rule}", "job:flexera-release-notes" })
            {
                var result = Assert.IsType<ObjectResult>(await controller.Run(key, default));
                Assert.Equal(StatusCodes.Status502BadGateway, result.StatusCode);
                Assert.DoesNotContain("Contoso", JsonSerializer.Serialize(result.Value));
            }
            var list = Assert.IsType<OkObjectResult>(await controller.List(default));
            Assert.DoesNotContain("Contoso", JsonSerializer.Serialize(list.Value));

            // Away from Azure the Container Apps jobs say so rather than pretending
            var (local, _) = Controller(connection, engine, new FakeJobs { Configured = false });
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, Status(await local.Run("job:connector-poller", default)));
        });
    }

    private static (ScheduledJobsController, PlatformDbContext) Controller(string connection, StubHandler engine, IContainerAppJobs jobs)
    {
        var services = new ServiceCollection().AddDbContext<PlatformDbContext>(o => o.UseSharedPostgres(connection)).BuildServiceProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["AUTO_ENGINE_URL"] = "http://engine.test" }).Build();
        var auto = new AdminAutoEngineClient(new SingleHandlerFactory(engine), config);
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, AdminId.ToString()), new Claim(ClaimTypes.Role, "Admin")], "test"));
        var controller = new ScheduledJobsController(services, auto, jobs, NullLogger<ScheduledJobsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services, User = user } },
        };
        return (controller, services.GetRequiredService<PlatformDbContext>());
    }

    private static int? Status(IActionResult result) => (result as ObjectResult)?.StatusCode;

    private static async Task WithDatabaseAsync(Func<string, Task> test)
    {
        var server = TestEnvironment.Postgres;
        var name = $"jobs_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            // Only the tables it touches: the full db scripts create server-wide roles, which races the other test projects
            await Execute(connection, $"""
                CREATE SCHEMA shared; CREATE SCHEMA platform;
                CREATE TABLE shared.users (id uuid PRIMARY KEY);
                INSERT INTO shared.users (id) VALUES ('{AdminId}');
                CREATE TABLE shared.audit_log (id uuid PRIMARY KEY, actor_user_id uuid, source_app text NOT NULL, action text NOT NULL,
                    entity_schema text NOT NULL, entity_table text NOT NULL, entity_id uuid, diff_json jsonb NOT NULL, occurred_at timestamptz NOT NULL);
                CREATE TABLE platform.automation_rules (id uuid PRIMARY KEY, name text NOT NULL, trigger_type text NOT NULL, is_enabled boolean NOT NULL,
                    is_built_in boolean NOT NULL, schedule_interval_minutes int NOT NULL, schedule_cron text, last_run_at timestamptz, last_run_status text);
                CREATE TABLE platform.automation_job_runs (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), rule_id uuid, status text NOT NULL, started_at timestamptz NOT NULL);
                """);
            await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "126_scheduled_job_state.sql")));
            await test(connection);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE {name} WITH (FORCE)");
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

    private sealed class FakeJobs : IContainerAppJobs
    {
        public bool Configured { get; init; } = true;
        public JobExecution? Latest { get; set; }
        public Exception? Fail { get; init; }
        public List<string> Started { get; } = [];
        public bool IsConfigured => Configured;
        public Task<JobExecution?> LatestAsync(string job, CancellationToken ct) => Fail is null ? Task.FromResult(Latest) : Task.FromException<JobExecution?>(Fail);
        public Task StartAsync(string job, CancellationToken ct) { Started.Add(job); return Task.CompletedTask; }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public Uri? Last { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request.RequestUri;
            return Task.FromResult(responder(request));
        }
    }

    private sealed class SingleHandlerFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class LeadAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "Lead")], AdminSignedCookieAuthHandler.SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AdminSignedCookieAuthHandler.SchemeName)));
        }
    }
}
