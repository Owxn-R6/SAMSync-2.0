using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

public sealed class SowApprovalTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    [Fact]
    public async Task Sow_final_generation_and_direct_final_status_are_blocked_only_when_policy_enabled()
    {
        var dbName = $"sow-gen-{Guid.NewGuid():N}";
        await using var isolated = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddKeyedScoped<SamSyncDbContext>(DataModes.LiveDbKey, (_, _) =>
                new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(dbName).Options));
        }));

        var client = isolated.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", Roles.Consultant);

        // Default off
        var defaultSettings = await client.GetFromJsonAsync<JsonObject>("/api/documents/sow-approval-settings");
        Assert.False((bool?)defaultSettings!["requireApprovalForFinal"]);

        var sowRes = await client.PostAsJsonAsync("/api/documents", new
        {
            documentName = "Customer SOW",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            status = "Draft",
            format = "Statement of Work"
        });
        Assert.Equal(HttpStatusCode.Created, sowRes.StatusCode);
        var sowId = (string)(await sowRes.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;

        async Task SaveAnswers(object answers) => Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/documents/{sowId}", new
        {
            id = sowId,
            documentName = "Customer SOW",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            status = "Draft",
            format = "Statement of Work",
            answers
        })).StatusCode);

        // Enable policy in shared.app_settings
        await using (var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            db.AppSettings.Add(new SharedAppSetting
            {
                Key = SowApprovalSettings.Key,
                Value = JsonSerializer.Serialize(new SowApprovalSettings { RequireApprovalForFinal = true }, JsonSerializerOptions.Web),
            });
            await db.SaveChangesAsync();
        }

        var enabledSettings = await client.GetFromJsonAsync<JsonObject>("/api/documents/sow-approval-settings");
        Assert.True((bool?)enabledSettings!["requireApprovalForFinal"]);

        // Draft generation works; direct Final generation is 409 Conflict; direct Final status on POST/PUT is 409 Conflict
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/documents/{sowId}/generate-pdf", new { status = "Draft" })).StatusCode);
        var blockedGen = await client.PostAsJsonAsync($"/api/documents/{sowId}/generate-pdf", new { status = "Final" });
        Assert.Equal(HttpStatusCode.Conflict, blockedGen.StatusCode);
        Assert.Contains("review approval", await blockedGen.Content.ReadAsStringAsync());

        var blockedPut = await client.PutAsJsonAsync($"/api/documents/{sowId}", new
        {
            id = sowId,
            documentName = "Customer SOW",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            status = "Final",
            format = "Statement of Work"
        });
        Assert.Equal(HttpStatusCode.Conflict, blockedPut.StatusCode);

        var blockedCreate = await client.PostAsJsonAsync("/api/documents", new
        {
            documentName = "Direct Final SOW",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            status = "Final",
            format = "Statement of Work"
        });
        Assert.Equal(HttpStatusCode.Conflict, blockedCreate.StatusCode);

        // Non-SOW documents can still go straight to Final
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/documents/doc-001/generate-pdf", new { status = "Final" })).StatusCode);

        // Turn policy off: SOW Final is allowed again
        await using (var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(dbName).Options))
        {
            var row = await db.AppSettings.FirstAsync(s => s.Key == SowApprovalSettings.Key);
            row.Value = JsonSerializer.Serialize(new SowApprovalSettings { RequireApprovalForFinal = false }, JsonSerializerOptions.Web);
            await db.SaveChangesAsync();
        }
        // Blank days refuse the Final PDF, and a SOW can't be marked Final by saving it either
        await SaveAnswers(new { products = new[] { "Snow Atlas" } });
        var blank = await client.PostAsJsonAsync($"/api/documents/{sowId}/generate-pdf", new { status = "Final" });
        Assert.Equal(HttpStatusCode.Conflict, blank.StatusCode);
        Assert.Contains("Snow Atlas: in hours (days)", await blank.Content.ReadAsStringAsync());
        var saveFinal = await client.PostAsJsonAsync("/api/documents", new
        {
            documentName = "Direct Final SOW",
            accountId = "acc-001",
            accountName = "Northbridge Financial Group",
            status = "Final",
            format = "Statement of Work"
        });
        Assert.Equal(HttpStatusCode.Conflict, saveFinal.StatusCode);
        var preview = await (await client.PostAsJsonAsync($"/api/documents/{sowId}/preview", new { })).Content.ReadFromJsonAsync<JsonObject>();
        Assert.NotEmpty(preview!["issueBlockers"]!.AsArray());

        await SaveAnswers(new { products = new[] { "Snow Atlas" }, days_atlas_ih = "2", days_journey_ih = "1" });
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/documents/{sowId}/generate-pdf", new { status = "Final" })).StatusCode);
    }

    [Fact]
    public async Task GeneratePdf_postgres_branch_blocks_Final_on_SOW_when_policy_enabled()
    {
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"sow-pg-{Guid.NewGuid():N}").Options);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Example Ltd" };
        var doc = new SamDocumentEntity
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            DocumentName = "SOW",
            DocumentFormat = "Statement of Work",
            Status = "Draft"
        };
        db.Accounts.Add(account);
        db.Documents.Add(doc);
        db.AppSettings.Add(new SharedAppSetting
        {
            Key = SowApprovalSettings.Key,
            Value = JsonSerializer.Serialize(new SowApprovalSettings { RequireApprovalForFinal = true }, JsonSerializerOptions.Web)
        });
        await db.SaveChangesAsync();

        var services = new ServiceCollection()
            .AddSingleton(db)
            .AddLogging()
            .BuildServiceProvider();
        var store = new InMemoryStore();
        var resolver = new DocumentDataResolver();
        var renderer = new DocumentHtmlRenderer();
        var controller = new DocumentGenerationController(
            services, store, resolver, renderer, new FakePdfRenderer(), new NullBlobStore(),
            services.GetRequiredService<ILogger<DocumentGenerationController>>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "c@example.test")], "test"))
                }
            }
        };

        var res = await controller.GeneratePdf(doc.Id.ToString(), new DocumentGenerationController.GeneratePdfRequest { Status = "Final" }, default);
        Assert.Equal(409, Status(res));
    }

    [Fact]
    public async Task Designated_sow_approver_enforced_while_keeping_four_eyes_and_non_sow_unchanged()
    {
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>()
            .UseInMemoryDatabase($"sow-review-{Guid.NewGuid():N}").Options);
        var author = new SharedUser { Id = Guid.NewGuid(), FullName = "Author", Email = "author@example.test", AppRole = Roles.Lead };
        var designated = new SharedUser { Id = Guid.NewGuid(), FullName = "Designated Lead", Email = "desig@example.test", AppRole = Roles.Lead };
        var otherLead = new SharedUser { Id = Guid.NewGuid(), FullName = "Other Lead", Email = "other@example.test", AppRole = Roles.Lead };
        db.Users.AddRange(author, designated, otherLead);

        var sow = new SamDocumentEntity
        {
            Id = Guid.NewGuid(),
            DocumentName = "SOW",
            DocumentFormat = "Statement of Work",
            CreatedByUserId = author.Id,
            ReviewStatus = DocumentReviewController.InReview,
            ReviewSubmittedByUserId = author.Id,
            UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };
        var sowSnap = new DocumentSnapshot { Id = Guid.NewGuid(), DocumentId = sow.Id, VersionNumber = 1, CreatedAt = DateTimeOffset.UtcNow.AddHours(-1) };
        sow.ReviewSnapshotId = sowSnap.Id;

        var hc = new SamDocumentEntity
        {
            Id = Guid.NewGuid(),
            DocumentName = "Healthcheck",
            DocumentFormat = "Classic Snow Healthcheck",
            CreatedByUserId = author.Id,
            ReviewStatus = DocumentReviewController.InReview,
            ReviewSubmittedByUserId = author.Id,
            UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };
        var hcSnap = new DocumentSnapshot { Id = Guid.NewGuid(), DocumentId = hc.Id, VersionNumber = 1, CreatedAt = DateTimeOffset.UtcNow.AddHours(-1) };
        hc.ReviewSnapshotId = hcSnap.Id;

        db.Documents.AddRange(sow, hc);
        db.DocumentSnapshots.AddRange(sowSnap, hcSnap);
        db.AppSettings.Add(new SharedAppSetting
        {
            Key = SowApprovalSettings.Key,
            Value = JsonSerializer.Serialize(new SowApprovalSettings
            {
                RequireApprovalForFinal = true,
                DesignatedApproverUserIds = [author.Id, designated.Id]
            }, JsonSerializerOptions.Web)
        });
        await db.SaveChangesAsync();

        var services = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        DocumentReviewController As(SharedUser u) => new(services)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, u.Email), new Claim(ClaimTypes.Role, u.AppRole)], "test"))
                }
            }
        };

        // 4-eyes still blocks self-approval even when author is in DesignatedApproverUserIds
        Assert.Equal(403, Status(await As(author).Approve(sow.Id.ToString(), null, default)));
        // Non-designated Lead gets 403 on SOW (both approve and return), but can still approve a Healthcheck
        var denied = await As(otherLead).Approve(sow.Id.ToString(), null, default);
        Assert.Equal(403, Status(denied));
        Assert.Equal(403, Status(await As(otherLead).Return(sow.Id.ToString(), new("Fix"), default)));
        Assert.Equal(200, Status(await As(otherLead).Approve(hc.Id.ToString(), null, default)));

        // Designated Lead can approve SOW, once nothing is blank
        var blank = await As(designated).Approve(sow.Id.ToString(), null, default);
        Assert.Equal(409, Status(blank));
        sow.AssessmentMetricsJson = """{"answers":{"products":["Snow Atlas"],"days_atlas_ih":"1","days_journey_ih":"1"}}""";
        await db.SaveChangesAsync();
        Assert.Equal(200, Status(await As(designated).Approve(sow.Id.ToString(), null, default)));
    }

    private sealed class FakePdfRenderer : IPdfRenderer
    {
        public Task<byte[]> RenderHtmlToPdfAsync(RenderedDocumentBundle bundle, PdfRenderOptions? options = null, CancellationToken ct = default)
            => Task.FromResult("%PDF-1.4\n"u8.ToArray());
    }

    private sealed class NullBlobStore : IDocumentBlobStore
    {
        public Task<string> UploadPdfAsync(string blobPath, byte[] pdfBytes, CancellationToken ct = default) => Task.FromResult(blobPath);
        public Task<byte[]?> DownloadPdfAsync(string blobUri, CancellationToken ct = default) => Task.FromResult<byte[]?>(null);
        public Task<bool> DeletePdfAsync(string blobUri, CancellationToken ct = default) => Task.FromResult(false);
    }
}
