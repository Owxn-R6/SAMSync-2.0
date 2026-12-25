using System.Security.Claims;
using System.Text.Json;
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
/// Issue #580: the Retention card (all off to start with, periods checked), its Preview (changes nothing), and the staff user's
/// Export and Anonymise now, which refuse yourself and the last active Admin. Real PostgreSQL where SAMSYNC_TEST_PG names a
/// throwaway server (CI does); without it the test fails and says how to start one. Non-Admins get 403: AdminApiTests.
/// </summary>
public sealed class RetentionControllerTests
{
    private static readonly Guid Me = Guid.NewGuid(), OtherAdmin = Guid.NewGuid(), Leaver = Guid.NewGuid();

    private static int Status(IActionResult r) => r switch { ObjectResult o => o.StatusCode ?? 200, FileContentResult => 200, _ => 0 };

    /// <summary>Records what it was asked to delete; anything with "fail" in it throws, as storage might.</summary>
    private sealed class Files : SamSyncOrbit.Documents.IDocumentBlobStore
    {
        public List<string> Deleted { get; } = [];
        public Task<string> UploadPdfAsync(string blobPath, byte[] pdfBytes, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<byte[]?> DownloadPdfAsync(string blobUriOrPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeletePdfAsync(string blobUriOrPath, CancellationToken ct = default)
        {
            if (blobUriOrPath.Contains("fail")) throw new InvalidOperationException("storage said no");
            Deleted.Add(blobUriOrPath);
            return Task.FromResult(true);
        }
    }

    private static RetentionController Api(PlatformDbContext db, Files? files = null) => new(new ServiceCollection().AddSingleton(db)
        .AddSingleton<SamSyncOrbit.Documents.IDocumentBlobStore>(files ?? new Files()).BuildServiceProvider())
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Me.ToString()), new Claim(ClaimTypes.Role, "Admin")], "test")) },
        },
    };

    [Fact]
    public async Task Settings_start_off_preview_changes_nothing_and_staff_anonymise_guards_hold()
    {
        var server = TestEnvironment.Postgres;
        var name = $"retention_admin_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            // ORBIT's readings table isn't in this model; the Preview thins it
            await Execute(connection, "CREATE SCHEMA IF NOT EXISTS orbit; CREATE TABLE orbit.account_metrics_daily (id uuid PRIMARY KEY, account_id uuid, metric_date date, source_platform text)");
            db.Users.AddRange(
                new SharedUser { Id = Me, FullName = "Me Admin", Email = "me@example.test", AppRole = "Admin" },
                new SharedUser { Id = OtherAdmin, FullName = "Other Admin", Email = "other@example.test", AppRole = "Admin", SignatureBlobUri = "signatures/fail.png" },
                new SharedUser { Id = Leaver, FullName = "Lea Leaver", Email = "lea@example.test", AppRole = "Consultant", IsActive = false, ArchivedAt = DateTimeOffset.UtcNow.AddYears(-2),
                    SignatureBlobUri = "https://example.blob.core.windows.net/generated-files/signatures/lea.png" });
            db.LocalCredentials.Add(new SharedLocalCredential { UserId = Leaver, PasswordHash = "hash" });
            await db.SaveChangesAsync();
            var files = new Files();
            var api = Api(db, files);

            // Every data set is off, with its default period
            var settings = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.Get(default)).Value, JsonSerializerOptions.Web);
            Assert.Equal(Retention.DataSets.Length, settings.GetProperty("dataSets").GetArrayLength());
            Assert.All(settings.GetProperty("dataSets").EnumerateArray(), d => Assert.False(d.GetProperty("enabled").GetBoolean()));

            // Saving checks every data set is there and in range, and is audited
            Assert.Equal(400, Status(await api.Set(new(new() { ["staff"] = new(true, 365) }), default)));
            var rules = Retention.DataSets.ToDictionary(d => d.Key, d => new RetentionRule(false, d.DefaultDays));
            rules["staff"] = new(true, 10);
            Assert.Equal(400, Status(await api.Set(new(rules), default)));
            rules["staff"] = new(true, 365);
            Assert.Equal(200, Status(await api.Set(new(rules), default)));
            Assert.True((await Retention.LoadSettingsAsync(db, default))["staff"].Enabled);
            Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "RetentionSettingsChanged"));

            // The preview counts the leaver and changes nothing
            var preview = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await api.Preview(default)).Value, JsonSerializerOptions.Web);
            Assert.Equal(1, preview.GetProperty("live").GetProperty("staff").GetInt32());
            Assert.Equal("Lea Leaver", (await db.Users.AsNoTracking().SingleAsync(u => u.Id == Leaver)).FullName);

            // Guards: a reason, never yourself, never the last active Admin
            Assert.Equal(400, Status(await api.AnonymiseUser(Leaver, new(""), default)));
            Assert.Equal(400, Status(await api.AnonymiseUser(Me, new("Leaving"), default)));
            Assert.Equal(404, Status(await api.AnonymiseUser(Guid.NewGuid(), new("Gone"), default)));
            await db.Users.Where(u => u.Id == Me).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, false));
            Assert.Equal(409, Status(await api.AnonymiseUser(OtherAdmin, new("Leaving"), default)));
            await db.Users.Where(u => u.Id == Me).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsActive, true));

            // Export, then anonymise: the id stays as "Former staff member", the sign-in goes, the audit row holds the reason only
            var export = Assert.IsType<FileContentResult>(await api.ExportUser(Leaver, new("Subject access request"), default));
            Assert.Contains("lea@example.test", System.Text.Encoding.UTF8.GetString(export.FileContents));
            Assert.DoesNotContain("hash", System.Text.Encoding.UTF8.GetString(export.FileContents));
            Assert.Equal(200, Status(await api.AnonymiseUser(Leaver, new("Left 2 years ago"), default)));
            Assert.Equal(200, Status(await api.AnonymiseUser(OtherAdmin, new("Leaving"), default)));   // another active Admin (me) is left
            var gone = await db.Users.AsNoTracking().SingleAsync(u => u.Id == Leaver);
            Assert.Equal((Retention.FormerStaff, $"former-staff-{Leaver}@removed.invalid", false), (gone.FullName, gone.Email, gone.IsActive));
            Assert.False(await db.LocalCredentials.AnyAsync(l => l.UserId == Leaver));
            // The signature file goes too; one storage refuses is only logged, and the audit row has the count, never the address
            Assert.Equal(["https://example.blob.core.windows.net/generated-files/signatures/lea.png"], files.Deleted);
            Assert.Null(gone.SignatureBlobUri);
            Assert.Null((await db.Users.AsNoTracking().SingleAsync(u => u.Id == OtherAdmin)).SignatureBlobUri);
            var diffs = await db.AuditLogs.AsNoTracking().Where(a => a.Action == "UserAnonymised").OrderBy(a => a.OccurredAt).Select(a => a.DiffJson).ToListAsync();
            Assert.Equal([1, 0], diffs.Select(d => JsonDocument.Parse(d).RootElement.GetProperty("signatureFilesDeleted").GetInt32()));
            Assert.All(diffs, d => Assert.DoesNotContain("signatures/", d));
            var audit = await db.AuditLogs.AsNoTracking().Where(a => a.Action == "UserAnonymised" || a.Action == "PersonalDataExported").Select(a => a.DiffJson).ToListAsync();
            Assert.Equal(3, audit.Count);
            Assert.All(audit, d => Assert.DoesNotContain("lea@example", d));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Execute(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
