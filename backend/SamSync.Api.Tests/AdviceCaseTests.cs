extern alias automation;
using System.Net;
using System.Net.Http.Json;
using automation::SamSync.Automation;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #434: "Create case" on a health check's advice items. The request goes on the outbound list as 'NotSent' through the
/// same database function as ORBIT's (db/070), and the sender never picks it up. The real-PostgreSQL parts run where
/// SAMSYNC_TEST_PG names a throwaway server (CI does); without it the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class AdviceCaseTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static string Server => TestEnvironment.Postgres;
    private static readonly AdviceCaseRequest Good = new("Tidy up the quarantine rules", "Hello,\n\nWe'd like to go through these with you.", "3 - Moderate", "Product guidance", "Health check follow-up");

    [Fact]
    public void A_request_follows_ORBITs_rules()
    {
        Assert.Null(DocumentsController.ValidateAdviceCase(Good));
        Assert.Null(DocumentsController.ValidateAdviceCase(Good with { Category = null, Subcategory = null }));
        Assert.NotNull(DocumentsController.ValidateAdviceCase(Good with { ShortDescription = " " }));
        Assert.NotNull(DocumentsController.ValidateAdviceCase(Good with { ShortDescription = new string('x', 161) }));
        Assert.NotNull(DocumentsController.ValidateAdviceCase(Good with { Details = "" }));
        Assert.NotNull(DocumentsController.ValidateAdviceCase(Good with { Priority = "3" }));
        Assert.NotNull(DocumentsController.ValidateAdviceCase(Good with { Subcategory = "Made up" }));
        // A customer never learns their technical health score
        Assert.Equal(CaseRaising.HealthScoreRefused, DocumentsController.ValidateAdviceCase(Good with { Details = "Your health score is 62/100." }));
        Assert.Equal(CaseRaising.HealthScoreRefused, DocumentsController.ValidateAdviceCase(Good with { Details = "Their healthscore is 62 out of 100." }));
        Assert.Equal(CaseRaising.HealthScoreRefused, DocumentsController.ValidateAdviceCase(Good with { ShortDescription = "Tech\u00ad health is amber" }));
        Assert.Equal("3", CaseRaising.PriorityCode(Good.Priority!));
    }

    [Fact]
    public async Task Cjt_can_ask_for_one_and_read_only_cannot()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        async Task<HttpStatusCode> Post(string role)
        {
            var c = isolated.CreateClient();
            c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
            c.DefaultRequestHeaders.Add("X-Dev-Role", role);
            return (await c.PostAsJsonAsync($"/api/documents/doc-x/advice/{Guid.NewGuid()}/case", Good)).StatusCode;
        }
        // Past the permission check: the in-memory store then says it needs the database
        Assert.Equal(HttpStatusCode.Conflict, await Post(Roles.Cjt));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(Roles.ReadOnly));
    }

    [Fact]
    public async Task A_request_is_kept_once_per_item_as_not_sent_and_never_picked_up_by_the_sender()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            var skipped = new[] { "003_seed_dev_data.sql", "007_orbit_seed_demo.sql", "014_password_rules_everyone_rechooses.sql" };
            foreach (var script in Directory.GetFiles(Path.Combine(RepositoryRoot(), "db"), "*.sql")
                         .Where(f => char.IsAsciiDigit(Path.GetFileName(f)[0]) && !skipped.Contains(Path.GetFileName(f)))
                         .Order(StringComparer.Ordinal))
                await Execute(connection, await File.ReadAllTextAsync(script));

            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Alpha Ltd", ServicenowAccountId = "a0000000000000000000000000000001", IsActive = true };
            var doc = new SamDocumentEntity { Id = Guid.NewGuid(), AccountId = account.Id, DocumentName = "Alpha healthcheck" };
            SamDocumentRecommendation Rec(string title) => new() { Id = Guid.NewGuid(), DocumentId = doc.Id, Severity = "PRIORITY IMPROVEMENTS REQUIRED", Title = title, Comment = title };
            var (first, second) = (Rec("Quarantine"), Rec("Agents"));
            // One at a time: the model doesn't know db/002's foreign keys
            db.Accounts.Add(account);
            db.PlatformConnections.Add(new SharedPlatformConnection { Id = Guid.NewGuid(), PlatformType = "ServiceNow", ConnectionName = "SN", AuthMode = "None", IsEnabled = true });
            await db.SaveChangesAsync();
            db.Documents.Add(doc);
            await db.SaveChangesAsync();
            db.DocumentRecommendations.AddRange(first, second);
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            var raised = await repo.RaiseAdviceCaseAsync(doc.Id.ToString(), first.Id.ToString(), Good, "cjt@example.test");
            Assert.Equal(("NotSent", 200), (raised.Item?.Status, raised.StatusCode));
            // Asking again, by someone else or after the document was saved and the item got a new id, is still the one request
            Assert.Equal(200, (await repo.RaiseAdviceCaseAsync(doc.Id.ToString(), first.Id.ToString(), Good with { ShortDescription = "Changed" }, "cjt@example.test")).StatusCode);
            var moved = Rec("Quarantine");
            first.ArchivedAt = DateTimeOffset.UtcNow;
            db.DocumentRecommendations.Add(moved);
            await db.SaveChangesAsync();
            Assert.Equal(200, (await repo.RaiseAdviceCaseAsync(doc.Id.ToString(), moved.Id.ToString(), Good, "cjt@example.test")).StatusCode);

            var job = await db.OutboundSyncJobs.AsNoTracking().SingleAsync();
            Assert.Equal(("NotSent", "samsync", "samsync.document_recommendations", "Create"), (job.Status, job.SourceApp, job.EntityTable, job.Operation));
            Assert.Contains("\"account\": \"a0000000000000000000000000000001\"", job.PayloadJson);
            Assert.Contains("\"priority\": \"3\"", job.PayloadJson);
            Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "AdviceCaseRequested" && a.EntityId == moved.Id));

            // The item shows it, the other one doesn't
            var cases = await repo.GetAdviceCasesAsync(doc.Id.ToString());
            Assert.Equal(("Alpha Ltd", "a0000000000000000000000000000001"), (cases!.Customer, cases.ServiceNowAccount));
            var item = Assert.Single(cases.Items);
            Assert.Equal((moved.Id.ToString(), "NotSent"), (item.RecommendationId, item.Status));

            // ORBIT still raises through its own door, onto the same list and still not sent
            await Execute(connection, "SELECT platform.record_orbit_servicenow_request('Alpha Ltd', 'connector|CRM', '{}')");
            Assert.Equal(["orbit|NotSent", "samsync|NotSent"],
                (await db.OutboundSyncJobs.AsNoTracking().ToListAsync()).Select(j => $"{j.SourceApp}|{j.Status}").Order());

            // The sender claims nothing, and leaves both as they were
            var services = new ServiceCollection()
                .AddDbContext<PlatformDbContext>(o => o.UseSharedPostgres(connection))
                .AddSingleton<IConnectorSecretStore, InMemoryConnectorSecretStore>()
                .AddHttpClient().BuildServiceProvider();
            var sent = await new OutboundSyncProcessor(new ConnectorSyncSupport(
                services.GetRequiredService<IServiceScopeFactory>(), new ConnectorAdapterRegistry([]), services.GetRequiredService<IHttpClientFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<ConnectorSyncWorker>.Instance)).ProcessOutboundAsync();
            Assert.Empty(sent.Jobs);
            Assert.All(await db.OutboundSyncJobs.AsNoTracking().ToListAsync(), j => Assert.Equal("NotSent", j.Status));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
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
