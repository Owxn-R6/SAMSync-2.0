using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Issue #554: an account's QBR pack as a branded PDF. It is ORBIT's latest review pack (#533) with the QBR dates, the licence
/// positions (#548) and, for finance roles only (FinanceAccess, as the source pages), the renewal forecast (#549) and the
/// savings ledger (#550). Made fresh for whoever downloads it, so it never shows more than they could see anyway, through the
/// PDF renderer the document generator uses. The "QBR Pack Ready" rule links here before a QBR. Every download is audited.
/// </summary>
[ApiController]
[Route("api/account-plans")]
[Authorize]
public sealed class QbrPackController(IServiceProvider services, ISamSyncRepository repo, IPdfRenderer pdfRenderer) : ControllerBase
{
    private PlatformDbContext? Db => services.GetService<PlatformDbContext>();

    [HttpGet("{accountId:guid}/qbr-pack")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Download(Guid accountId, CancellationToken ct)
    {
        if (Db is not { } db) return Conflict(new { error = "The QBR pack needs the database." });
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (account is null) return NotFound();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var plan = await db.AccountPlans.AsNoTracking().FirstOrDefaultAsync(p => p.AccountId == accountId, ct);
        var last = (await AccountPlans.LastQbrsAsync(db, [accountId], today, ct)).TryGetValue(accountId, out var d) ? d : (DateOnly?)null;
        var owner = plan?.QbrOwnerUserId is Guid o ? await db.Users.AsNoTracking().Where(u => u.Id == o).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        var pack = await db.DocumentSnapshots.AsNoTracking()
            .Where(s => s.SourceApp == "orbit" && s.AccountId == accountId && s.Title.EndsWith(AccountPlans.ReviewPackTitleEnd))
            .OrderByDescending(s => s.CreatedAt).Select(s => new { s.RenderedHtml, s.CreatedAt }).FirstOrDefaultAsync(ct);
        var theme = await db.DocumentThemes.AsNoTracking().Where(t => t.IsDefault && t.IsActive && t.ArchivedAt == null).FirstOrDefaultAsync(ct);

        var id = accountId.ToString();
        var licences = (await repo.GetSnowAtlasAsync(id, ct))?.LicencePositions ?? [];
        var finance = FinanceAccess.Allowed(User);
        RenewalForecastSummary? renewals = null;
        AccountSavingsController.Totals? savings = null;
        if (finance)
        {
            var settings = HealthScoreSettings.Parse(await repo.GetAppSettingAsync(HealthScoreSettings.Key, ct));
            renewals = RenewalForecast.Compute(await repo.GetRenewalsAsync(id, ct), await repo.GetOrbitIndicatorRowsAsync(ct), settings, today, 12);
            savings = AccountSavingsController.TotalsOf(await db.AccountSavings.AsNoTracking().Where(s => s.AccountId == accountId).ToListAsync(ct), today);
        }

        var content = new QbrPack.Content(account.Name, today, last, AccountPlans.NextQbrDue(last, plan?.QbrCadenceSetOn, plan?.QbrCadenceMonths), owner,
            pack?.RenderedHtml, pack is null ? null : DateOnly.FromDateTime(pack.CreatedAt.UtcDateTime), licences, renewals, savings);
        var html = QbrPack.Html(content, theme?.PrimaryColor);
        var pdf = await pdfRenderer.RenderHtmlToPdfAsync(new RenderedDocumentBundle(html, "", "", [], html), new PdfRenderOptions { DisplayHeaderFooter = false }, ct);

        var email = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = email.Length == 0 ? null : await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct),
            SourceApp = "samsync",
            Action = "QbrPackDownloaded",
            EntitySchema = "shared",
            EntityTable = "accounts",
            EntityId = accountId,
            DiffJson = JsonSerializer.Serialize(new { actorEmail = email, data = new { reviewPack = pack is not null, finance } }, JsonSerializerOptions.Web),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return File(pdf, "application/pdf", $"QBR pack {QbrPack.FileSafe(account.Name)} {today:yyyy-MM-dd}.pdf");
    }
}

/// <summary>Issue #554: the QBR pack's HTML. Everything from the database is encoded, and ORBIT's pack goes through the document sanitiser.</summary>
public static partial class QbrPack
{
    public sealed record Content(string AccountName, DateOnly Today, DateOnly? LastQbr, DateOnly? NextQbr, string? OwnerName,
        string? ReviewPackHtml, DateOnly? ReviewPackOn, IReadOnlyList<LicencePublisherTrend> Licences,
        RenewalForecastSummary? Renewals, AccountSavingsController.Totals? Savings);

    private const string DefaultColour = "#6b3f6b";
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    private static string Day(DateOnly? d) => d is DateOnly x ? x.ToString("d MMMM yyyy", Uk) : "not set";
    private static string Money(decimal v) => v.ToString("C0", Uk);

    public static string FileSafe(string name) => SafeName().Replace(name, "").Trim() is { Length: > 0 } s ? s : "account";

    public static string Html(Content c, string? themeColour)
    {
        // Only a plain hex colour reaches the CSS: the theme is admin-entered text
        var colour = themeColour is not null && HexColour().IsMatch(themeColour) ? themeColour : DefaultColour;
        var b = new StringBuilder("<!DOCTYPE html><html lang=\"en-GB\"><head><meta charset=\"utf-8\"><title>QBR pack</title><style>")
            .Append("@page{size:A4;margin:12mm}body{margin:0;color:#1f2937;font:13px/1.5 'Segoe UI',Arial,sans-serif;-webkit-print-color-adjust:exact;print-color-adjust:exact}")
            .Append("header{padding:22px 26px;border-radius:12px;color:#fff;background:").Append(colour).Append("}header h1{margin:6px 0 2px;font-size:28px}header p{margin:0;opacity:.9}")
            .Append("section{margin-top:24px;break-inside:avoid-page}h2{margin:0 0 10px;font-size:18px;color:").Append(colour).Append("}")
            .Append("table{width:100%;border-collapse:collapse}th{text-align:left;font-size:12px;color:#555}td,th{padding:6px 4px;border-top:1px solid #e5e7eb}.n{text-align:right}")
            .Append(".pack{border:1px solid #e5e7eb;border-radius:12px;padding:12px 18px}.pack small{display:block;color:#555}.muted{color:#555}footer{margin-top:28px;color:#555;font-size:11px}")
            .Append("</style></head><body>");

        b.Append("<header><div>Quarterly business review</div><h1>").Append(E(c.AccountName)).Append("</h1><p>Prepared ").Append(Day(c.Today)).Append("</p></header>");

        b.Append("<section><h2>QBR</h2><table><tbody>")
            .Append("<tr><td>Last QBR</td><td>").Append(c.LastQbr is null ? "none logged" : Day(c.LastQbr)).Append("</td></tr>")
            .Append("<tr><td>Next QBR due</td><td>").Append(Day(c.NextQbr)).Append("</td></tr>")
            .Append("<tr><td>QBR owner</td><td>").Append(E(c.OwnerName ?? "Nobody")).Append("</td></tr></tbody></table></section>");

        b.Append("<section><h2>Technical health review (ORBIT)</h2>");
        if (c.ReviewPackHtml is null) b.Append("<p class=\"muted\">No review pack has been saved in ORBIT yet. Make one there and it appears here.</p>");
        else b.Append("<p class=\"muted\">ORBIT's review pack of ").Append(Day(c.ReviewPackOn)).Append(".</p><div class=\"pack\">").Append(HtmlSanitizer.Sanitize(c.ReviewPackHtml)).Append("</div>");
        b.Append("</section>");

        // Newest point per publisher: what they own against what they need now
        var latest = c.Licences.Select(t => (t.Publisher, Point: t.Points.LastOrDefault())).Where(x => x.Point is not null).ToList();
        if (latest.Count > 0)
        {
            b.Append("<section><h2>Licence positions</h2><table><thead><tr><th>Publisher</th><th class=\"n\">Owned</th><th class=\"n\">Needed</th><th class=\"n\">Shortfall</th><th>As at</th></tr></thead><tbody>");
            foreach (var (publisher, p) in latest)
                b.Append("<tr><td>").Append(E(publisher)).Append("</td><td class=\"n\">").Append(p!.Owned).Append("</td><td class=\"n\">").Append(p.Required?.ToString() ?? "-")
                    .Append("</td><td class=\"n\">").Append(p.Shortfall?.ToString() ?? "-").Append("</td><td>").Append(E(p.Date)).Append("</td></tr>");
            b.Append("</tbody></table></section>");
        }

        if (c.Renewals is { } r)
        {
            b.Append("<section><h2>Renewals in the next ").Append(r.Months).Append(" months</h2>");
            if (r.Count == 0) b.Append("<p class=\"muted\">None.</p>");
            else
            {
                b.Append("<p>").Append(r.Count).Append(" worth ").Append(Money(r.Value)).Append(", ").Append(Money(r.Weighted)).Append(" weighted by ORBIT's health band.</p>")
                    .Append("<table><thead><tr><th>Ends</th><th>Decide by</th><th class=\"n\">Value</th><th>Band</th></tr></thead><tbody>");
                foreach (var row in r.Rows)
                    b.Append("<tr><td>").Append(E(row.EndDate)).Append("</td><td>").Append(E(row.DecideBy)).Append("</td><td class=\"n\">")
                        .Append(row.Value is decimal v ? Money(v) : "not set").Append("</td><td>").Append(E(row.Band)).Append("</td></tr>");
                b.Append("</tbody></table>");
            }
            b.Append("</section>");
        }

        if (c.Savings is { } s)
            b.Append("<section><h2>Savings</h2><table><tbody>")
                .Append("<tr><td>Realised</td><td class=\"n\">").Append(Money(s.Realised)).Append("</td></tr>")
                .Append("<tr><td>Realised this year</td><td class=\"n\">").Append(Money(s.RealisedThisYear)).Append("</td></tr>")
                .Append("<tr><td>Still to realise</td><td class=\"n\">").Append(Money(s.Potential)).Append("</td></tr></tbody></table></section>");

        b.Append("<footer>Made in Sync from the latest saved figures. ORBIT's figures are as ORBIT saved them.</footer></body></html>");
        return b.ToString();
    }

    [GeneratedRegex("^#[0-9a-fA-F]{3,8}$")]
    private static partial Regex HexColour();

    [GeneratedRegex(@"[^\w \-]")]
    private static partial Regex SafeName();
}
