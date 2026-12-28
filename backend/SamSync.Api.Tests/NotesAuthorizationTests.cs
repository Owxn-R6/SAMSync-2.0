using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #186: ReadOnly can't write notes; only the author, an Admin or a Lead can delete one; the author comes
/// from the signed-in user; and retiring an account has its own API scope.
/// </summary>
public sealed class NotesAuthorizationTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Author = "author@example.test";

    private static HttpClient Client(WebApplicationFactory<Program> f, string role, string user = Author)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        client.DefaultRequestHeaders.Add("X-Dev-User", user);
        return client;
    }

    private static object NewNote() => new
    {
        entityType = "Account",
        entityId = "acc-001",
        authorName = "Somebody Else",
        authorRole = "Admin",
        authorEmail = "victim@example.test",
        body = "Called the customer."
    };

    private static async Task<TimelineNote> Create(HttpClient client)
    {
        var res = await client.PostAsJsonAsync("/api/notes", NewNote());
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<TimelineNote>())!;
    }

    [Fact]
    public async Task ReadOnly_cannot_write_a_note()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var res = await Client(isolated, "ReadOnly").PostAsJsonAsync("/api/notes", NewNote());
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task The_create_response_names_the_signed_in_user_not_the_body()
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var note = await Create(Client(isolated, "Consultant"));
        Assert.Equal(Author, note.AuthorName);
        Assert.Equal("Consultant", note.AuthorRole);
    }

    [Theory]
    [InlineData("Consultant", Author, HttpStatusCode.NoContent)]
    [InlineData("Admin", "admin@example.test", HttpStatusCode.NoContent)]
    [InlineData("Lead", "lead@example.test", HttpStatusCode.NoContent)]
    [InlineData("Consultant", "other@example.test", HttpStatusCode.Forbidden)]
    [InlineData("Support", "victim@example.test", HttpStatusCode.Forbidden)]
    [InlineData("CJT", "other@example.test", HttpStatusCode.Forbidden)]
    [InlineData("ReadOnly", "other@example.test", HttpStatusCode.Forbidden)]
    public async Task Only_the_author_an_admin_or_a_lead_can_delete_a_note(string role, string user, HttpStatusCode expected)
    {
        await using var isolated = factory.WithWebHostBuilder(_ => { });
        var note = await Create(Client(isolated, "Consultant"));
        var client = Client(isolated, role, user);

        var res = await client.DeleteAsync($"/api/notes/{note.Id}");

        Assert.Equal(expected, res.StatusCode);
        var left = (await client.GetFromJsonAsync<List<TimelineNote>>($"/api/notes?entityType={note.EntityType}"))!;
        Assert.Equal(expected == HttpStatusCode.Forbidden, left.Any(n => n.Id == note.Id));
    }

    [Fact]
    public async Task Retiring_needs_the_retire_scope_not_the_delete_scope()
    {
        var auth = factory.Services.GetRequiredService<IAuthorizationService>();
        var apiClient = ApiClientAuthService.BuildPrincipal(
            new SharedApiClient { Id = Guid.NewGuid(), Name = "T", ClientId = "sam_cli_t", PermissionsJson = """{"accounts":"admin"}""" },
            "test");

        Assert.True((await auth.AuthorizeAsync(apiClient, AuthorizationPolicies.AccountsDelete)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(apiClient, AuthorizationPolicies.AccountsRetire)).Succeeded);

        apiClient.Identities.First().AddClaim(new(ApiClientAuthService.ScopeClaim, "accounts:retire"));
        Assert.True((await auth.AuthorizeAsync(apiClient, AuthorizationPolicies.AccountsRetire)).Succeeded);
    }

    [Fact]
    public async Task Postgres_repository_checks_the_author_and_audits_the_delete()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"notes-{Guid.NewGuid():N}")
            .Options;
        await using var db = new PlatformDbContext(options);
        var author = new SharedUser { Id = Guid.NewGuid(), FullName = "Jo Bloggs", Email = Author, AppRole = Roles.Consultant };
        db.Users.Add(author);
        db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Other", Email = "other@example.test" });
        await db.SaveChangesAsync();
        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());

        var note = await repo.CreateNoteAsync(new TimelineNote { AuthorName = "Somebody Else", AuthorRole = Roles.Admin, Body = "x" }, Author);
        Assert.Equal("Jo Bloggs", note.AuthorName);
        Assert.Equal(Roles.Consultant, note.AuthorRole);

        Assert.Equal(NoteDeleteResult.NotAllowed, await repo.DeleteNoteAsync(note.Id, "other@example.test", canDeleteAny: false));
        Assert.Equal(NoteDeleteResult.NotAllowed, await repo.DeleteNoteAsync(note.Id, "api-client:sam_cli_t", canDeleteAny: false));
        Assert.Empty(await db.AuditLogs.ToListAsync());

        Assert.Equal(NoteDeleteResult.Deleted, await repo.DeleteNoteAsync(note.Id, Author, canDeleteAny: false));
        var log = await db.AuditLogs.SingleAsync();
        Assert.Equal("NoteDeleted", log.Action);
        Assert.Equal(author.Id, log.ActorUserId);
        Assert.Equal(Guid.Parse(note.Id), log.EntityId);
        Assert.NotNull((await db.TimelineNotes.SingleAsync()).ArchivedAt);
        Assert.Equal(NoteDeleteResult.NotFound, await repo.DeleteNoteAsync(note.Id, Author, canDeleteAny: true));
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
