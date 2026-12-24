using System.Text.Json;
using Npgsql;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Services;

/// <summary>
/// Issue #16: moves inline note attachments (data: URLs in shared.timeline_notes.attachments_json) to Blob Storage
/// and leaves a blob key in their place. Safe to run again: only entries that still have a data: URL are touched, and
/// each goes to the same key every time. Run by hand from the deploy runbook: dotnet SamSync.Api.dll migrate-note-attachments
/// </summary>
public static class NoteAttachmentMigration
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<int> RunAsync(IConfiguration configuration, TextWriter log, CancellationToken ct = default)
    {
        var store = BlobNoteAttachmentStore.FromConfiguration(configuration);
        var live = configuration.GetConnectionString("Default");
        if (store is null || string.IsNullOrWhiteSpace(live))
        {
            await log.WriteLineAsync("STORAGE_ACCOUNT_URL and ConnectionStrings__Default must be set. Nothing was moved.");
            return 1;
        }

        await MigrateAsync(live, DataModes.Live, store, log, ct);
        var demo = configuration.GetConnectionString("Demo");
        if (!string.IsNullOrWhiteSpace(demo) && demo != live) await MigrateAsync(demo, DataModes.Demo, store, log, ct);
        return 0;
    }

    /// <summary>prefix: the data mode, so the demo database's files never mix with live ones. Returns the files moved.</summary>
    public static async Task<int> MigrateAsync(string connectionString, string prefix, INoteAttachmentStore store, TextWriter log, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);

        var rows = new List<(Guid Id, string Json)>();
        await using (var select = new NpgsqlCommand(
            "SELECT id, attachments_json::text FROM shared.timeline_notes " +
            "WHERE jsonb_path_exists(attachments_json, '$[*] ? (@.dataUrl starts with \"data:\")')", conn))
        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct)) rows.Add((reader.GetGuid(0), reader.GetString(1)));
        }

        var moved = 0;
        foreach (var (id, json) in rows)
        {
            var attachments = JsonSerializer.Deserialize<List<NoteAttachment>>(json, JsonOptions) ?? [];
            for (var i = 0; i < attachments.Count; i++)
            {
                var a = attachments[i];
                if (a?.DataUrl is null || !a.DataUrl.StartsWith("data:", StringComparison.Ordinal)) continue;
                if (NoteAttachmentRules.Decode(a.DataUrl) is not { } bytes)
                {
                    await log.WriteLineAsync($"Note {id}: attachment {i} could not be read and stays inline.");
                    continue;
                }
                var key = $"{prefix}/notes/{id:N}-{i}";
                await store.UploadAsync(key, bytes, a.ContentType, ct);
                (a.BlobKey, a.DataUrl, a.FileSizeBytes) = (key, null, bytes.Length);
                moved++;
            }

            // Unchanged since it was read, so a note edited meanwhile is left for the next run
            await using var update = new NpgsqlCommand(
                "UPDATE shared.timeline_notes SET attachments_json = @new::jsonb WHERE id = @id AND attachments_json = @old::jsonb", conn);
            update.Parameters.AddWithValue("id", id);
            update.Parameters.AddWithValue("new", JsonSerializer.Serialize(attachments, JsonOptions));
            update.Parameters.AddWithValue("old", json);
            await update.ExecuteNonQueryAsync(ct);
        }

        await log.WriteLineAsync($"{prefix}: {moved} attachment(s) moved from {rows.Count} note(s).");
        return moved;
    }
}
