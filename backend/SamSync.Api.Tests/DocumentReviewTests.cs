using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #137: submit, return and approve a document, and who may do which.</summary>
public sealed class DocumentReviewTests
{
    private static int Status(IActionResult r) => r switch
    {
        ObjectResult o => o.StatusCode ?? 200,
        StatusCodeResult s => s.StatusCode,
        _ => 0,
    };

    [Fact]
    public async Task Only_another_Lead_or_Admin_can_approve_and_approval_freezes_the_submitted_version()
    {
        var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-review-{Guid.NewGuid():N}").Options);
        var author = new SharedUser { Id = Guid.NewGuid(), FullName = "Author", Email = "author@example.test" };
        var lead = new SharedUser { Id = Guid.NewGuid(), FullName = "Lead", Email = "lead@example.test" };
        var consultant = new SharedUser { Id = Guid.NewGuid(), FullName = "Other", Email = "other@example.test" };
        db.Users.AddRange(author, lead, consultant);
        var doc = new SamDocumentEntity { Id = Guid.NewGuid(), DocumentName = "Healthcheck", CreatedByUserId = author.Id, UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2) };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        var services = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        DocumentReviewController As(SharedUser u, string role) => new(services)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, u.Email), new Claim(ClaimTypes.Role, role)], "test")),
                },
            },
        };
        var id = doc.Id.ToString();
        DocumentReviewController.ReviewNotePayload Note(string? n) => new(n);

        // Nothing generated yet, so there's nothing to sign off
        Assert.Equal(409, Status(await As(author, Roles.Consultant).Submit(id, null, default)));

        var v1 = new DocumentSnapshot { Id = Guid.NewGuid(), DocumentId = doc.Id, VersionNumber = 1, DataSnapshotJson = """{"a":1,"b":[1]}""", CreatedAt = DateTimeOffset.UtcNow.AddHours(-1) };
        db.DocumentSnapshots.Add(v1);
        await db.SaveChangesAsync();
        Assert.Equal(200, Status(await As(author, Roles.Consultant).Submit(id, Note("Ready"), default)));
        Assert.Equal(409, Status(await As(author, Roles.Consultant).Submit(id, null, default)));

        // A Consultant can't approve; the author can't approve their own even as a Lead
        Assert.Equal(403, Status(await As(consultant, Roles.Consultant).Approve(id, null, default)));
        Assert.Equal(403, Status(await As(author, Roles.Lead).Approve(id, null, default)));
        // Returning needs a note
        Assert.Equal(400, Status(await As(lead, Roles.Lead).Return(id, Note("  "), default)));
        Assert.Equal(200, Status(await As(lead, Roles.Lead).Return(id, Note("Fix the totals"), default)));
        Assert.Equal(DocumentReviewController.ChangesRequested, (await db.Documents.AsNoTracking().SingleAsync()).ReviewStatus);
        Assert.Equal(409, Status(await As(lead, Roles.Lead).Approve(id, null, default)));

        // Resubmitted, then approved: exactly the submitted version is frozen and signed off
        Assert.Equal(200, Status(await As(author, Roles.Consultant).Submit(id, null, default)));
        Assert.Equal(200, Status(await As(lead, Roles.Admin).Approve(id, Note("Looks good"), default)));
        var saved = await db.Documents.AsNoTracking().SingleAsync();
        Assert.Equal((DocumentReviewController.Approved, "Final", v1.Id, lead.Id), (saved.ReviewStatus, saved.Status, saved.FrozenSnapshotId, saved.ReviewedByUserId));
        Assert.True((await db.DocumentSnapshots.AsNoTracking().SingleAsync()).IsFrozen);
        Assert.Equal(4, await db.AuditLogs.CountAsync(a => a.EntityId == doc.Id));
    }

    [Fact]
    public void Snapshot_diff_lists_changed_added_and_removed_fields()
    {
        var changes = SnapshotDiff.ChangedFields("""{"a":1,"b":[1,2],"c":{"d":"x"}}""", """{"a":1,"b":[1,3],"c":{"e":"x"}}""", 10);
        Assert.Equal([new("b[1]", "2", "3"), new("c.d", "\"x\"", null), new("c.e", null, "\"x\"")], changes);
        Assert.Empty(SnapshotDiff.ChangedFields("not json", "not json", 10));
    }

    [Fact]
    public async Task Changes_compares_any_two_versions_of_the_same_document_only()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-changes-{Guid.NewGuid():N}").Options);
        var doc = new SamDocumentEntity { Id = Guid.NewGuid(), DocumentName = "Healthcheck" };
        db.Documents.Add(doc);
        DocumentSnapshot Version(int n, Guid docId) => new()
        {
            Id = Guid.NewGuid(), DocumentId = docId, VersionNumber = n, DataSnapshotJson = $$"""{"a":{{n}}}""", RenderedHtml = $"<p>{n}</p>",
        };
        var v1 = Version(1, doc.Id);
        var v2 = Version(2, doc.Id);
        var v3 = Version(3, doc.Id);
        var foreign = Version(1, Guid.NewGuid());
        db.DocumentSnapshots.AddRange(v1, v2, v3, foreign);
        await db.SaveChangesAsync();
        var controller = new DocumentReviewController(new ServiceCollection().AddSingleton(db).BuildServiceProvider());
        async Task<DocumentReviewController.ChangesResponse> Get(Guid to, Guid? from) => Assert.IsType<DocumentReviewController.ChangesResponse>(
            Assert.IsType<OkObjectResult>(await controller.Changes(doc.Id.ToString(), to, from, default)).Value);

        var previous = await Get(v3.Id, null);
        Assert.Equal((2, "<p>2</p>", "<p>3</p>"), (previous.ComparedWith, previous.FromHtml, previous.ToHtml));
        var chosen = await Get(v3.Id, v1.Id);
        Assert.Equal([new("a", "1", "3")], chosen.Fields);
        Assert.Null((await Get(v1.Id, null)).FromHtml);
        Assert.IsType<NotFoundResult>(await controller.Changes(doc.Id.ToString(), v3.Id, foreign.Id, default));
        Assert.IsType<NotFoundResult>(await controller.Changes(doc.Id.ToString(), foreign.Id, null, default));
    }
}

/// <summary>Major/minor version numbers, and documents with a Final version being kept.</summary>
public sealed class DocumentVersioningTests
{
    [Fact]
    public void Next_version_starts_at_1_0_and_steps_minor_or_major()
    {
        Assert.Equal((1, 0), DocumentVersioning.Next(null, major: true));
        var v12 = new DocumentSnapshot { VersionMajor = 1, VersionMinor = 2 };
        Assert.Equal((1, 3), DocumentVersioning.Next(v12, major: false));
        Assert.Equal((2, 0), DocumentVersioning.Next(v12, major: true));
        Assert.Equal("1.2", v12.VersionLabel);
    }

    [Fact]
    public async Task A_document_that_has_had_a_Final_version_cant_be_deleted()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-issued-{Guid.NewGuid():N}").Options);
        var issued = new SamDocumentEntity { Id = Guid.NewGuid(), DocumentName = "Issued" };
        var draftOnly = new SamDocumentEntity { Id = Guid.NewGuid(), DocumentName = "Draft only" };
        db.Documents.AddRange(issued, draftOnly);
        db.DocumentSnapshots.AddRange(
            new DocumentSnapshot { Id = Guid.NewGuid(), DocumentId = issued.Id, IsFrozen = true, Status = "Final" },
            new DocumentSnapshot { Id = Guid.NewGuid(), DocumentId = draftOnly.Id });
        await db.SaveChangesAsync();
        var repo = new SamSync.Api.Data.PostgresSamSyncRepository(db, new NullBus(), null!);

        Assert.Equal(SamSync.Api.Data.DocumentMutationStatus.Issued, await repo.DeleteDocumentAsync(issued.Id.ToString(), "a@example.test"));
        Assert.Equal(SamSync.Api.Data.DocumentMutationStatus.Success, await repo.DeleteDocumentAsync(draftOnly.Id.ToString(), "a@example.test"));
    }

    private sealed class NullBus : SamSyncOrbit.SharedData.Messaging.IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default) => Task.CompletedTask;
    }
}
