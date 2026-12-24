using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>
/// ServiceNow is read from the cases out (2026-12-21). The cases dataset is filtered to our assignment group; the
/// accounts and contacts datasets then read exactly the records those cases point at, by sys_id, instead of a filter of
/// their own:
/// <list type="bullet">
/// <item>accounts: the account of every open case, and of every case updated within <see cref="Lookback"/>. They land on
/// the ServiceNow account mappings page as Pending until someone maps them.</item>
/// <item>contacts: the contact named on those cases, only where the case's account is mapped to a SAMSync customer.</item>
/// </list>
/// </summary>
public static class ServiceNowCaseScope
{
    /// <summary>How far back a closed case still brings its account in. Set to null to use the whole case history.</summary>
    public static readonly TimeSpan? Lookback = TimeSpan.FromDays(365);

    /// <summary>sys_ids per request, so the URL stays well under ServiceNow's limit.</summary>
    public const int BatchSize = 100;

    /// <summary>The sys_ids the dataset should read, or null when the dataset isn't read from the cases.</summary>
    public static async Task<IReadOnlyList<string>?> SysIdsAsync(
        PlatformDbContext db, Guid connectionId, string datasetKey, DateTimeOffset now, CancellationToken ct)
    {
        var key = datasetKey.Trim().ToLowerInvariant();
        if (key is not ("accounts" or "contacts")) return null;

        var cases = await db.ConnectorRecords.AsNoTracking()
            .Where(r => r.ConnectionId == connectionId && r.DatasetKey == "cases" && r.ArchivedAt == null)
            .Select(r => new { r.PayloadJson, r.SourceUpdatedAt })
            .ToListAsync(ct);

        var mapped = key == "contacts"
            ? (await db.AccountIdentifiers.AsNoTracking()
                    .Where(i => i.AccountId != null && i.ArchivedAt == null && i.IdentifierType == "servicenow_account_id")
                    .Select(i => i.IdentifierValue)
                    .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var since = Lookback is { } lookback ? now - lookback : DateTimeOffset.MinValue;
        var ids = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in cases)
        {
            using var doc = JsonDocument.Parse(c.PayloadJson);
            var root = doc.RootElement;
            var isOpen = string.Equals(Value(root, "active"), "true", StringComparison.OrdinalIgnoreCase);
            if (!isOpen && (c.SourceUpdatedAt ?? DateTimeOffset.MinValue) < since) continue;

            var account = Value(root, "account");
            if (account is null) continue;
            if (mapped is null)
            {
                ids.Add(account);
            }
            else if (mapped.Contains(account) && Value(root, "contact") is { } contact)
            {
                ids.Add(contact);
            }
        }

        return ids.ToList();
    }

    /// <summary>
    /// Issue #468: ServiceNow cases still "Unknown" whose stored copy was read before contact_type was (db/074). The cases
    /// poll is incremental, so an unchanged case would never be read again; these are re-read once, open ones first. Once
    /// read, the stored copy has contact_type (even empty), so each case drops off this list.
    /// </summary>
    public static async Task<IReadOnlyList<string>> OriginUnreadSysIdsAsync(PlatformDbContext db, Guid connectionId, CancellationToken ct)
    {
        var rows = await db.ConnectorRecords.AsNoTracking()
            .Where(r => r.ConnectionId == connectionId && r.DatasetKey == "cases" && r.ArchivedAt == null)
            .Join(db.Cases.AsNoTracking().Where(c => c.CaseSource == "ServiceNow" && c.RaisedVia == CaseOrigin.Unknown && c.ArchivedAt == null),
                r => r.ExternalId, c => c.ServicenowCaseId, (r, c) => new { r.ExternalId, r.PayloadJson, c.IsActive })
            .ToListAsync(ct);

        return rows
            .Where(r =>
            {
                using var doc = JsonDocument.Parse(r.PayloadJson);
                return !doc.RootElement.TryGetProperty("contact_type", out _);
            })
            .OrderByDescending(r => r.IsActive)
            .Select(r => r.ExternalId)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The dataset's filter config with its query replaced by these sys_ids (other settings, such as table, kept).</summary>
    public static string FilterFor(string? filterConfigJson, IEnumerable<string> sysIds)
    {
        var config = (string.IsNullOrWhiteSpace(filterConfigJson) ? null : JsonNode.Parse(filterConfigJson) as JsonObject) ?? [];
        config["query"] = "sys_idIN" + string.Join(",", sysIds);
        return config.ToJsonString();
    }

    // ServiceNow is read with sysparm_display_value=all, so a field may be {"value","display_value"}; a reference keeps its sys_id in "value".
    private static string? Value(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("value", out var v)) el = v;
        var text = el.ValueKind switch
        {
            JsonValueKind.String => el.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
