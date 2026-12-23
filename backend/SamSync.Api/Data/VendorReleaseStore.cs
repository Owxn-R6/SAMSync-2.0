using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.ReleaseNotes;

namespace SamSync.Api.Data;

/// <summary>
/// Vendor release notes pages (shared.vendor_release_notes, db/021). SAMSync saves a page when someone presses the
/// Sync button on docs.flexera.com, the same row the FlexeraDocs connector would write for that URL.
/// </summary>
public interface IVendorReleaseStore
{
    /// <summary>Every stored page, or null when the table can't be read from here.</summary>
    Task<IReadOnlyList<SharedVendorReleaseNote>?> ListAsync(CancellationToken ct = default);

    Task SaveAsync(FlexeraReleaseNotePage page, DateTimeOffset now, CancellationToken ct = default);
}

public sealed class PostgresVendorReleaseStore(
    PlatformDbContext requestDb,
    [FromKeyedServices(DataModes.LiveDbKey)] PlatformDbContext? liveDb = null,
    ActiveDataMode? dataMode = null) : IVendorReleaseStore
{
    // Issue #319: release notes are public, so demo mode reads and saves live's.
    private readonly PlatformDbContext db = requestDb.ReferenceDb(liveDb, dataMode);

    public async Task<IReadOnlyList<SharedVendorReleaseNote>?> ListAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.VendorReleaseNotes.AsNoTracking().ToListAsync(ct);
        }
        catch (Exception e) when ((e as PostgresException ?? e.InnerException as PostgresException) is { } pg && OrbitIndicatorReader.NotSetUp(pg.SqlState))
        {
            return null;
        }
    }

    public async Task SaveAsync(FlexeraReleaseNotePage page, DateTimeOffset now, CancellationToken ct = default)
    {
        var note = await db.VendorReleaseNotes.FirstOrDefaultAsync(n => n.Url == page.Url, ct);
        VendorReleaseNotes.Apply(note, page, now, n => db.VendorReleaseNotes.Add(n));
        await db.SaveChangesAsync(ct);
    }
}

public sealed class InMemoryVendorReleaseStore(InMemoryStore store) : IVendorReleaseStore
{
    public Task<IReadOnlyList<SharedVendorReleaseNote>?> ListAsync(CancellationToken ct = default)
    {
        lock (store.VendorReleaseNotes)
        {
            return Task.FromResult<IReadOnlyList<SharedVendorReleaseNote>?>(store.VendorReleaseNotes.ToList());
        }
    }

    public Task SaveAsync(FlexeraReleaseNotePage page, DateTimeOffset now, CancellationToken ct = default)
    {
        lock (store.VendorReleaseNotes)
        {
            var note = store.VendorReleaseNotes.FirstOrDefault(n => n.Url == page.Url);
            VendorReleaseNotes.Apply(note, page, now, store.VendorReleaseNotes.Add);
        }
        return Task.CompletedTask;
    }
}

internal static class VendorReleaseNotes
{
    /// <summary>
    /// Same rules as the connector pipeline (ConnectorUpsertPipeline.ProjectFlexeraReleaseNote): keyed by URL,
    /// last_checked_at moves on every save, last_changed_at only when the text hash changes.
    /// KEEP IN STEP with ProjectFlexeraReleaseNote in backend/SamSync.Automation/ConnectorUpsertPipeline.cs.
    /// </summary>
    public static void Apply(SharedVendorReleaseNote? existing, FlexeraReleaseNotePage page, DateTimeOffset now, Action<SharedVendorReleaseNote> add)
    {
        var note = existing ?? new SharedVendorReleaseNote
        {
            Id = Guid.NewGuid(),
            Vendor = "Flexera",
            Url = page.Url,
            FirstSeenAt = now,
            LastChangedAt = now,
        };

        if (existing is not null && !string.Equals(note.ContentSha256, page.ContentSha256, StringComparison.OrdinalIgnoreCase))
        {
            note.LastChangedAt = now;
        }

        note.ProductSlug = page.ProductSlug;
        note.ProductName = page.ProductName;
        note.PageSlug = page.PageSlug;
        note.Title = page.Title;
        note.ContentText = page.ContentText;
        note.ContentHtml = page.ContentHtml;
        note.ContentSha256 = page.ContentSha256;
        note.LastCheckedAt = now;

        if (existing is null) add(note);
    }
}
