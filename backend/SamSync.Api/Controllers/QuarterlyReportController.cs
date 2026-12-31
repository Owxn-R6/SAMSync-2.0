using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Q = SamSync.Api.Data.QuarterlyFigures;

namespace SamSync.Api.Controllers;

/// <summary>The quarterly management report, its PDF, and which sections each person wants. CJT, Leads and Admins only.</summary>
[ApiController]
[Route("api/reports/quarterly")]
[Authorize(Policy = AuthorizationPolicies.QuarterlyRead)]
public sealed class QuarterlyReportController(IServiceProvider services, IPdfRenderer pdfRenderer) : ControllerBase
{
    private const string PreferenceKey = "quarterly";
    private SamSyncDbContext? Db => services.GetService<SamSyncDbContext>();

    public sealed record Choice(IReadOnlyList<string> Sections, bool Short);

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] string? quarter, [FromQuery] bool mine, CancellationToken ct)
        => await ReportAsync(quarter, mine, ct) is { } report ? Ok(report) : BadRequest(new { error = "Choose one of the last 8 quarters." });

    [HttpGet("sections")]
    public async Task<Choice> Sections(CancellationToken ct)
    {
        var saved = Db is { } db && await UserIdAsync(db, ct) is { } id
            ? await db.UserPreferences.AsNoTracking().Where(p => p.UserId == id).Select(p => p.DashboardPrefsJson).FirstOrDefaultAsync(ct)
            : null;
        var mine = saved is null ? null : JsonNode.Parse(saved)?[PreferenceKey];
        return mine is null ? new(Q.DefaultSections, false) : Clean(mine.Deserialize<Choice>(JsonSerializerOptions.Web)!);
    }

    [HttpPut("sections")]
    public async Task<Choice> SaveSections([FromBody] Choice choice, CancellationToken ct)
    {
        var clean = Clean(choice);
        if (Db is { } db && await UserIdAsync(db, ct) is { } id)
        {
            var row = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == id, ct);
            if (row is null) db.UserPreferences.Add(row = new SharedUserPreference { UserId = id });
            // ORBIT keeps its own keys in the same column, so only ours is replaced
            var all = JsonNode.Parse(row.DashboardPrefsJson) as JsonObject ?? [];
            all[PreferenceKey] = JsonSerializer.SerializeToNode(clean, JsonSerializerOptions.Web);
            row.DashboardPrefsJson = all.ToJsonString();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return clean;
    }

    [HttpGet("pdf")]
    public async Task<IActionResult> Pdf([FromQuery] string? quarter, [FromQuery] bool mine, [FromQuery] string? sections, [FromQuery(Name = "short")] bool brief, CancellationToken ct)
    {
        if (await ReportAsync(quarter, mine, ct) is not { } report) return BadRequest(new { error = "Choose one of the last 8 quarters." });
        var html = QuarterlyPdf.Html(report, sections is null ? Q.DefaultSections : sections.Split(','), brief, DateTimeOffset.UtcNow);
        var pdf = await pdfRenderer.RenderHtmlToPdfAsync(new RenderedDocumentBundle(html, "", "", [], html), new PdfRenderOptions { DisplayHeaderFooter = false }, ct);
        if (Db is { } db)
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = await UserIdAsync(db, ct),
                SourceApp = "samsync",
                Action = "QuarterlyReportDownloaded",
                EntitySchema = "shared",
                EntityTable = "accounts",
                DiffJson = JsonSerializer.Serialize(new { actorEmail = User.FindFirstValue(ClaimTypes.Email), data = new { report.Quarter, mine } }, JsonSerializerOptions.Web),
                OccurredAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }
        return File(pdf, "application/pdf", $"Quarterly report {report.Quarter}.pdf");
    }

    private static Choice Clean(Choice c) => new([.. Q.AllSections.Select(s => s.Id).Where((c.Sections ?? []).Contains)], c.Short);

    private async Task<Q.Report?> ReportAsync(string? key, bool mine, CancellationToken ct)
    {
        var today = LondonClock.Today();
        Q.Quarter? quarter = string.IsNullOrEmpty(key)
            ? Q.Quarter.Default(today)
            : Enumerable.Range(0, 8).Select(i => (Q.Quarter?)Q.Quarter.Of(today).Add(-i)).FirstOrDefault(x => x!.Value.Key == key);
        if (quarter is not { } q) return null;
        // Without a database (local development) there is nothing to count
        if (Db is not { } db) return Q.Compute(Q.Input.Empty, q, today);
        var me = mine ? await UserIdAsync(db, ct) ?? Guid.Empty : (Guid?)null;
        return Q.Compute(await QuarterlyReader.ReadAsync(db, q, ct), q, today, me);
    }

    private async Task<Guid?> UserIdAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        return email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
    }
}

/// <summary>The report on paper: the headline row, Worth knowing and the chosen sections. Never the person by person table.</summary>
public static class QuarterlyPdf
{
    private const int MaxRows = 5;
    private static readonly System.Globalization.CultureInfo Uk = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
    private static string E(object? s) => WebUtility.HtmlEncode(Convert.ToString(s, Uk) ?? "");

    private static string Show(object? v, string type) => v switch
    {
        null => "-",
        string s when type == "date" => E(DateOnly.ParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("d MMM yyyy", Uk)),
        decimal d => E(d.ToString("#,0.##", Uk)),
        _ => E(v),
    };

    public static string Html(Q.Report r, IReadOnlyCollection<string> sections, bool brief, DateTimeOffset madeAt)
    {
        var made = TimeZoneInfo.ConvertTime(madeAt, LondonClock.Zone).ToString("d MMMM yyyy 'at' HH:mm", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));
        var b = new StringBuilder("<!DOCTYPE html><html lang=\"en-GB\"><head><meta charset=\"utf-8\"><title>Quarterly report</title><style>")
            .Append("@page{size:A4;margin:12mm}body{margin:0;color:#1f2937;font:11.5px/1.45 'Segoe UI',Arial,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}")
            .Append("header{padding:18px 22px;border-radius:12px;color:#fff;background:#6b3f6b}header h1{margin:4px 0 2px;font-size:22px}header p{margin:0}")
            .Append("h2{margin:14px 0 6px;font-size:15px;color:#6b3f6b;break-after:avoid}section{break-inside:avoid-page}")
            .Append(".figures{display:flex;flex-wrap:wrap;gap:8px}.figures div{flex:1 1 21%;border:1px solid #e5e7eb;border-radius:8px;padding:5px 8px}")
            .Append(".figures b{display:block;font-size:16px}.figures small{display:block;color:#555}table{width:100%;border-collapse:collapse;margin-top:8px}")
            .Append("th{text-align:left;color:#555;font-size:10.5px}td,th{padding:3px 4px;border-top:1px solid #e5e7eb}.n{text-align:right}.muted{color:#555;margin:6px 0}")
            .Append("</style></head><body>");
        b.Append("<header><div>Quarterly report").Append(r.Mine ? ", my customers" : "").Append("</div><h1>").Append(E(r.Label)).Append("</h1><p>")
            .Append(r.Partial ? $"Quarter not finished: {r.Days} of {r.TotalDays} days." : "Finished quarter.").Append(" Made ").Append(E(made)).Append(".</p></header>");

        b.Append("<section><h2>At a glance</h2><div class=\"figures\">");
        foreach (var h in r.Headlines)
            b.Append("<div>").Append(E(h.Label)).Append("<b>").Append(E(h.Value)).Append("</b><small>").Append(E(h.Change)).Append(h.Verdict.Length > 0 ? $" ({h.Verdict})" : "").Append("</small></div>");
        b.Append("</div></section><section><h2>Worth knowing</h2>");
        if (r.Insights.Count == 0) b.Append("<p class=\"muted\">Nothing stands out this quarter.</p>");
        else b.Append("<ul>").Append(string.Concat(r.Insights.Select(i => $"<li>{E(i.Text)}</li>"))).Append("</ul>");
        b.Append("</section>");

        foreach (var s in r.Sections.Where(s => !brief && sections.Contains(s.Id)))
        {
            b.Append("<section><h2>").Append(E(s.Title)).Append("</h2><div class=\"figures\">");
            foreach (var f in s.Figures)
                b.Append("<div>").Append(E(f.Label)).Append("<b>").Append(E(f.Value)).Append("</b>").Append(f.Note is null ? "" : $"<small>{E(f.Note)}</small>").Append("</div>");
            b.Append("</div>");
            if (s.Tables.FirstOrDefault(t => !t.Private) is { Rows.Count: > 0 } table)
            {
                string Align(int i) => table.Columns[i].Type == "number" ? " class=\"n\"" : "";
                b.Append("<table><thead><tr>").Append(string.Concat(table.Columns.Select((c, i) => $"<th{Align(i)}>{E(c.Label)}</th>"))).Append("</tr></thead><tbody>");
                foreach (var row in table.Rows.Take(MaxRows))
                    b.Append("<tr>").Append(string.Concat(row.Select((c, i) => $"<td{Align(i)}>{Show(c.V, table.Columns[i].Type)}</td>"))).Append("</tr>");
                b.Append("</tbody></table>");
                if (table.Rows.Count > MaxRows) b.Append("<p class=\"muted\">And ").Append(table.Rows.Count - MaxRows).Append(" more in Sync.</p>");
            }
            foreach (var note in s.Notes) b.Append("<p class=\"muted\">").Append(E(note)).Append("</p>");
            b.Append("</section>");
        }
        return b.Append("</body></html>").ToString();
    }
}
