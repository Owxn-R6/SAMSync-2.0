using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SamSync.Api.Models;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #16: note attachments go to Blob Storage through the API, and old inline ones keep working.</summary>
public sealed class NoteAttachmentBlobTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private sealed class FakeStore : INoteAttachmentStore
    {
        public ConcurrentDictionary<string, (byte[] Bytes, string Type)> Blobs { get; } = new();

        public Task UploadAsync(string key, byte[] content, string contentType, CancellationToken ct = default)
        {
            Blobs[key] = (content, contentType);
            return Task.CompletedTask;
        }

        public Task<byte[]?> DownloadAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Blobs.TryGetValue(key, out var b) ? b.Bytes : null);
    }

    private static readonly string Pdf = "data:application/pdf;base64," + Convert.ToBase64String("%PDF-1"u8.ToArray());

    private static HttpClient Client(WebApplicationFactory<Program> f, string role = "Consultant")
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Dev-Role", role);
        client.DefaultRequestHeaders.Add("X-Dev-User", "author@example.test");
        return client;
    }

    private static async Task<TimelineNote> Post(HttpClient client, object attachment)
    {
        var res = await client.PostAsJsonAsync("/api/notes", new { entityType = "Account", entityId = "acc-001", body = "See file", attachments = new[] { attachment } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<TimelineNote>())!;
    }

    [Fact]
    public async Task An_upload_goes_to_the_store_and_downloads_as_an_attachment()
    {
        var store = new FakeStore();
        await using var f = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<INoteAttachmentStore>(store)));
        var client = Client(f);

        var note = await Post(client, new { id = "a1", fileName = "quote.pdf", contentType = "application/pdf", dataUrl = Pdf, blobKey = "live/notes/someone-elses" });

        var saved = Assert.Single(note.Attachments);
        Assert.Null(saved.DataUrl);
        Assert.StartsWith("live/notes/", saved.BlobKey);
        Assert.NotEqual("live/notes/someone-elses", saved.BlobKey);
        Assert.Equal(("%PDF-1", "application/pdf"), (Encoding.ASCII.GetString(store.Blobs[saved.BlobKey!].Bytes), store.Blobs[saved.BlobKey!].Type));

        var res = await Client(f, "ReadOnly").GetAsync($"/api/notes/{note.Id}/attachments/a1");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("%PDF-1", await res.Content.ReadAsStringAsync());
        Assert.Equal("attachment", res.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("quote.pdf", res.Content.Headers.ContentDisposition.FileNameStar);
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("application/pdf", res.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Without_storage_the_file_stays_inline_and_still_downloads()
    {
        await using var f = factory.WithWebHostBuilder(_ => { });
        var client = Client(f);
        var note = await Post(client, new { id = "a1", fileName = "quote.pdf", contentType = "application/pdf", dataUrl = Pdf, blobKey = "live/notes/x" });

        var saved = Assert.Single(note.Attachments);
        Assert.Equal(Pdf, saved.DataUrl);
        Assert.Null(saved.BlobKey);
        var res = await client.GetAsync($"/api/notes/{note.Id}/attachments/a1");
        Assert.Equal("%PDF-1", await res.Content.ReadAsStringAsync());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task An_unknown_note_or_attachment_is_not_found()
    {
        await using var f = factory.WithWebHostBuilder(_ => { });
        var client = Client(f);
        var note = await Post(client, new { id = "a1", fileName = "quote.pdf", contentType = "application/pdf", dataUrl = Pdf });
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/notes/{note.Id}/attachments/nope")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/notes/nope/attachments/a1")).StatusCode);
    }

    [Fact]
    public void Inline_data_urls_decode_whether_base64_or_percent_encoded()
    {
        Assert.Equal("%PDF-1", Encoding.ASCII.GetString(NoteAttachmentRules.Decode(Pdf)!));
        Assert.Equal("Passed, ok", Encoding.UTF8.GetString(NoteAttachmentRules.Decode("data:text/plain;charset=utf-8,Passed%2C%20ok")!));
        Assert.Null(NoteAttachmentRules.Decode("data:application/pdf;base64,***"));
        Assert.Null(NoteAttachmentRules.Decode("javascript:alert(1)"));
        Assert.Null(NoteAttachmentRules.Decode(null));
    }

    [Fact]
    public async Task The_migration_moves_inline_files_once_and_keeps_others_on_real_postgres()
    {
        var server = TestEnvironment.Postgres;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options;
            var (inline, done, none) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            await using (var db = new PlatformDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.TimelineNotes.AddRange(
                    Note(inline, $$"""[{"id":"a","fileName":"q.pdf","contentType":"application/pdf","fileSizeBytes":1,"dataUrl":"{{Pdf}}"},{"id":"b","fileName":"t.txt","contentType":"text/plain","dataUrl":"data:text/plain,hi%20there"}]"""),
                    Note(done, """[{"id":"a","fileName":"q.pdf","contentType":"application/pdf","fileSizeBytes":6,"blobKey":"demo/notes/existing"}]"""),
                    Note(none, "[]"));
                await db.SaveChangesAsync();
            }

            var store = new FakeStore();
            Assert.Equal(2, await NoteAttachmentMigration.MigrateAsync(connection, DataModes.Demo, store, TextWriter.Null));
            Assert.Equal(0, await NoteAttachmentMigration.MigrateAsync(connection, DataModes.Demo, store, TextWriter.Null));

            Assert.Equal("%PDF-1", Encoding.ASCII.GetString(store.Blobs[$"demo/notes/{inline:N}-0"].Bytes));
            Assert.Equal(("hi there", "text/plain"), (Encoding.UTF8.GetString(store.Blobs[$"demo/notes/{inline:N}-1"].Bytes), store.Blobs[$"demo/notes/{inline:N}-1"].Type));
            Assert.Equal(2, store.Blobs.Count);

            await using var check = new PlatformDbContext(options);
            var repo = new SamSync.Api.Data.PostgresSamSyncRepository(check, new SamSyncOrbit.SharedData.Messaging.PostgresOutboxMessageBus(check));
            var a = (await repo.GetNoteAttachmentAsync(inline.ToString(), "a"))!;
            Assert.Equal((null, $"demo/notes/{inline:N}-0", 6L, "q.pdf"), (a.DataUrl, a.BlobKey, a.FileSizeBytes, a.FileName));
            Assert.Equal("demo/notes/existing", (await repo.GetNoteAttachmentAsync(done.ToString(), "a"))!.BlobKey);
        }
        finally
        {
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static SharedTimelineNote Note(Guid id, string json)
        => new() { Id = id, EntityId = Guid.NewGuid(), Body = "n", AttachmentsJson = json };

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
