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
        var changes = SnapshotDiff.ChangedPaths("""{"a":1,"b":[1,2],"c":{"d":"x"}}""", """{"a":1,"b":[1,3],"c":{"e":"x"}}""", 10);
        Assert.Equal(["b[1]", "c.d", "c.e"], changes);
        Assert.Empty(SnapshotDiff.ChangedPaths("not json", "not json", 10));
    }
}
