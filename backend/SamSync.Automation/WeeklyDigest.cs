using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

/// <summary>Issue #176. Set on the "digest.weekly" rule's conditions; anything missing or unreadable uses the default.</summary>
public sealed record DigestSettings(int RenewalDays = 90)
{
    public static DigestSettings Parse(string? conditionsJson)
    {
        var result = new DigestSettings();
        if (string.IsNullOrWhiteSpace(conditionsJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(conditionsJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("renewalDays", out var r)
                && r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out var days) && days is >= 1 and <= 730
                    ? new(days) : result;
        }
        catch (JsonException)
        {
            return result;
        }
    }
}

public sealed record DigestLine(string Text, string Link);
public sealed record DigestSection(string Title, IReadOnlyList<DigestLine> Lines);
public sealed record OwnerDigest(Guid UserId, IReadOnlyList<DigestSection> Sections);

/// <summary>Issue #176: what each owner needs to act on this week. No score is worked out here; ORBIT's are only repeated.</summary>
public static class WeeklyDigest
{
    public const string JobKey = "digest.weekly";

    private static readonly TimeZoneInfo Uk = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    /// <summary>The rule's own settings, with the response limits of the escalation rule.</summary>
    public static async Task<IReadOnlyList<OwnerDigest>> BuildForRuleAsync(
        SamSyncDbContext db, string? conditionsJson, DateTimeOffset now, CancellationToken ct)
    {
        var escalationRule = await db.AutomationRules.AsNoTracking()
            .FirstOrDefaultAsync(r => r.IsBuiltIn && r.JobKey == Escalations.JobKey, ct);
        return await BuildAsync(db, DigestSettings.Parse(conditionsJson),
            EscalationThresholds.Parse(escalationRule?.ConditionsJson), now, ct);
    }

    /// <summary>One digest per active user who has something to report and hasn't opted out.</summary>
    public static async Task<IReadOnlyList<OwnerDigest>> BuildAsync(
        SamSyncDbContext db, DigestSettings settings, EscalationThresholds thresholds, DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Uk).DateTime);
        var weekEnd = today.AddDays(7);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.ArchivedAt == null && a.RetiredAt == null)
            .ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var optedOut = (await db.UserPreferences.AsNoTracking()
            .Where(p => !p.IsMorningSummaryEnabled)
            .Select(p => p.UserId)
            .ToListAsync(ct)).ToHashSet();
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var profiles = (await db.AccountProfiles.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct))
            .Where(p => accounts.ContainsKey(p.AccountId)).ToList();

        var owners = profiles
            .Select(p => (p.AccountId, Owner: Escalations.OwnerOf(p, lookups, users).Id))
            .Where(x => x.Owner is { } id && users.ContainsKey(id))
            .ToDictionary(x => x.AccountId, x => x.Owner!.Value);

        var found = new Dictionary<Guid, Dictionary<string, List<DigestLine>>>();
        void Add(Guid? userId, string section, string text, string link)
        {
            if (userId is not { } id || !users.ContainsKey(id) || optedOut.Contains(id)) return;
            if (!found.TryGetValue(id, out var sections)) found[id] = sections = [];
            if (!sections.TryGetValue(section, out var lines)) sections[section] = lines = [];
            lines.Add(new(text, link));
        }
        Guid? OwnerOfAccount(Guid accountId) => owners.TryGetValue(accountId, out var id) ? id : null;

        foreach (var p in profiles.Where(p => p.IsHotCustomer).OrderBy(p => accounts[p.AccountId]))
            Add(OwnerOfAccount(p.AccountId), "HOT customers", accounts[p.AccountId], $"/accounts/{p.AccountId}");

        var weekAgo = now.AddDays(-7);
        var ended = await db.HotCustomerPeriods.AsNoTracking().Where(h => h.EndedAt >= weekAgo).Select(h => h.AccountId).Distinct().ToListAsync(ct);
        foreach (var p in profiles.Where(p => !p.IsHotCustomer && ended.Contains(p.AccountId)))
            Add(OwnerOfAccount(p.AccountId), "No longer HOT this week", accounts[p.AccountId], $"/accounts/{p.AccountId}");

        var lastRenewalDay = today.AddDays(settings.RenewalDays);
        var renewals = await db.AccountRenewals.AsNoTracking()
            .Where(r => r.ArchivedAt == null && !r.IsExpired && !r.IsNoticeServed && r.Outcome == "Open"
                        && r.EndDate >= today && r.EndDate <= lastRenewalDay)
            .OrderBy(r => r.EndDate)
            .ToListAsync(ct);
        foreach (var r in renewals.Where(r => accounts.ContainsKey(r.AccountId)))
            Add(r.OwnerUserId ?? OwnerOfAccount(r.AccountId), $"Renewals due in {settings.RenewalDays} days, notice not served",
                $"{accounts[r.AccountId]}: ends {Day(r.EndDate)}", $"/accounts/{r.AccountId}");

        foreach (var i in await Escalations.ReadAsync(db, thresholds, now, ct))
            Add(i.OwnerUserId, "Cases waiting for a response",
                $"{i.AccountName}: {i.Title} (no reply from our team for {i.HoursQuiet:0.#} working hours{(i.EscalatedAt is null ? "" : ", escalated to Leads")})", i.Link);

        // Warning signs (issue #172), with the admin's thresholds
        var signs = HealthScoreSettings.Parse((await db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Key == HealthScoreSettings.Key, ct))?.Value);
        var lastTouch = await db.AccountActivities.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .GroupBy(a => a.AccountId)
            .Select(g => new { g.Key, Date = g.Max(a => a.ActivityDate) })
            .ToDictionaryAsync(a => a.Key, a => a.Date, ct);
        var champions = (await db.Contacts.AsNoTracking()
                .Where(c => c.ArchivedAt == null && c.StakeholderRole == "Champion")
                .ToListAsync(ct))
            .ToLookup(c => c.AccountId);
        foreach (var (accountId, owner) in owners.OrderBy(o => accounts[o.Key]))
        {
            int? quiet = lastTouch.TryGetValue(accountId, out var touched) ? today.DayNumber - touched.DayNumber : null;
            if (quiet is null || quiet >= signs.NoContactDays)
                Add(owner, "Warning signs",
                    $"{accounts[accountId]}: {(quiet is null ? "no contact logged" : $"no contact logged for {quiet} days")}", $"/accounts/{accountId}");

            // Only recorded champions, unlike the account page, which also flags having none
            var list = champions[accountId].ToList();
            if (list.Count > 0 && list.All(c => c.ApplicationLastActiveAt is { } at
                    && today.DayNumber - DateOnly.FromDateTime(at.UtcDateTime).DayNumber >= signs.ChampionQuietDays))
                Add(owner, "Warning signs",
                    $"{accounts[accountId]}: champion at risk ({string.Join(", ", list.Select(c => c.FullName))})", $"/accounts/{accountId}");
        }

        // ORBIT's own band, connector findings and Extender states (issue #172), as ORBIT saved them each day. Nothing is scored here
        var since = today.AddDays(-14);
        var weekBefore = today.AddDays(-7);
        await using var orbit = OrbitDbContext.On(db);
        var readings = (await orbit.AccountMetricsDaily.AsNoTracking()
                .Where(m => m.SourcePlatform == "SnowAtlas" && m.HealthJson != null && m.MetricDate >= since)
                .Select(m => new { m.AccountId, m.MetricDate, m.HealthJson })
                .ToListAsync(ct))
            .ToLookup(m => m.AccountId);
        foreach (var (accountId, owner) in owners.OrderBy(o => accounts[o.Key]))
        {
            var days = readings[accountId].OrderByDescending(m => m.MetricDate).ToList();
            if (days.Count == 0) continue;
            var latest = OrbitReading.Parse(days[0].HealthJson);
            var before = days.FirstOrDefault(m => m.MetricDate <= weekBefore) is { } old ? OrbitReading.Parse(old.HealthJson) : null;
            if (before?.Band is { } was && latest.Band is { } nowBand && was != nowBand)
                Add(owner, "ORBIT health changed this week",
                    $"{accounts[accountId]}: {was} to {nowBand}{(latest.Score is int sc ? $" (score {sc})" : "")}", $"/accounts/{accountId}");
            foreach (var line in latest.Warnings)
                Add(owner, "Warning signs", $"{accounts[accountId]}: {line}", $"/accounts/{accountId}");
        }

        var tasks = await db.ConsultancyTasks.AsNoTracking()
            .Where(t => t.ArchivedAt == null && t.StatusCode != "Completed" && t.BookedAt != null)
            .ToListAsync(ct);
        foreach (var t in tasks.OrderBy(t => t.BookedAt))
        {
            var due = DateOnly.FromDateTime(t.BookedAt!.Value.UtcDateTime);
            if (due <= weekEnd)
                Add(t.AssignedUserId, "Tasks and follow-ups", $"{t.TaskName}: {(due < today ? "overdue since" : "due")} {Day(due)}", "/tasks");
        }

        var followUps = await db.AccountActivities.AsNoTracking()
            .Where(a => a.ArchivedAt == null && !a.FollowUpDone && a.FollowUpDate != null && a.FollowUpDate <= weekEnd)
            .OrderBy(a => a.FollowUpDate)
            .ToListAsync(ct);
        foreach (var a in followUps.Where(a => accounts.ContainsKey(a.AccountId)))
        {
            var who = FollowUpOwnerOf(a, users);
            var due = a.FollowUpDate!.Value;
            Add(who, "Tasks and follow-ups",
                $"{accounts[a.AccountId]}: {a.ActivityType} follow-up {(due < today ? "overdue since" : "due")} {Day(due)}", $"/accounts/{a.AccountId}");
        }

        return found.Select(u => new OwnerDigest(u.Key, u.Value.Select(s => new DigestSection(s.Key, s.Value)).ToList())).ToList();
    }

    /// <summary>The picked user first (#486); an older typed name is matched by name; with neither, whoever logged it.</summary>
    internal static Guid? FollowUpOwnerOf(SamAccountActivity a, IReadOnlyDictionary<Guid, string> users) =>
        a.FollowUpOwnerUserId ?? (string.IsNullOrWhiteSpace(a.FollowUpOwner)
            ? a.CreatedByUserId
            : users.Where(u => string.Equals(u.Value, a.FollowUpOwner.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(u => (Guid?)u.Key).FirstOrDefault());

    /// <summary>The short line shown in the app.</summary>
    public static string Summary(OwnerDigest digest) => string.Join("; ", digest.Sections.Select(s => $"{s.Title}: {s.Lines.Count}")) + ".";

    /// <summary>The email, as plain text and as HTML. Without a site address the links stay as paths.</summary>
    public static (string Text, string Html) Render(OwnerDigest digest, string? siteUrl)
    {
        var root = siteUrl?.Trim().TrimEnd('/') ?? string.Empty;
        const string optOut = "To stop this email, untick \"Daily and weekly digest\" under notification preferences in Sync.";
        var text = new StringBuilder();
        var html = new StringBuilder("<!doctype html><html><body style=\"font-family:Arial,sans-serif;font-size:14px\">");
        foreach (var section in digest.Sections)
        {
            text.Append(section.Title).Append('\n');
            html.Append("<h3>").Append(WebUtility.HtmlEncode(section.Title)).Append("</h3><ul>");
            foreach (var line in section.Lines)
            {
                text.Append("- ").Append(line.Text).Append(' ').Append(root).Append(line.Link).Append('\n');
                html.Append("<li><a href=\"").Append(WebUtility.HtmlEncode(root + line.Link)).Append("\">")
                    .Append(WebUtility.HtmlEncode(line.Text)).Append("</a></li>");
            }
            text.Append('\n');
            html.Append("</ul>");
        }
        text.Append(optOut).Append('\n');
        html.Append("<p>").Append(WebUtility.HtmlEncode(optOut)).Append("</p></body></html>");
        return (text.ToString(), html.ToString());
    }

    /// <summary>The parts of one ORBIT reading the digest repeats, copied and bounded, never worked out.</summary>
    private sealed record OrbitReading(string? Band, int? Score, IReadOnlyList<string> Warnings)
    {
        private static readonly Dictionary<string, string> Bands = new() { ["green"] = "Green", ["amber"] = "Amber", ["red"] = "Red" };

        public static OrbitReading Parse(string? json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json ?? "{}");
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) return new(null, null, []);
                var band = Str(r, "band") is { } b && Bands.TryGetValue(b, out var word) ? word : null;
                int? score = r.TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) && n is >= 0 and <= 100 ? n : null;
                var warnings = new List<string>();
                // ORBIT's own finding for each Snow Atlas connector that isn't syncing (TechHealth, key "connector|name")
                foreach (var f in Items(r, "fixes"))
                    if (Str(f, "key")?.StartsWith("connector|", StringComparison.Ordinal) == true && Str(f, "title") is { } title)
                        warnings.Add(title);
                // Switched-off Extenders aren't counted by ORBIT's score either
                foreach (var x in Items(r, "extenders"))
                    if (!(x.TryGetProperty("disabled", out var d) && d.ValueKind == JsonValueKind.True) && Str(x, "state") is "red" or "amber")
                        warnings.Add($"Snow Atlas host {Str(x, "name") ?? "Extender"} is {(Str(x, "state") == "red" ? "Red: not running" : "Amber: running with errors")}");
                return new(band, band is null ? null : score, warnings);
            }
            catch (JsonException)
            {
                return new(null, null, []);
            }
        }

        private static IEnumerable<JsonElement> Items(JsonElement o, string key) =>
            o.TryGetProperty(key, out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Take(50)
                : [];

        private static string? Str(JsonElement o, string key) =>
            o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()?.Trim() is { Length: > 0 } t
                ? t.Length <= 150 ? t : t[..150]
                : null;
    }

    internal static string Day(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
