using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #554: the QBR pack PDF. Money only for finance roles, ORBIT's pack sanitised, every download audited.</summary>
public sealed class QbrPackTests
{
    private sealed class Capture : IPdfRenderer
    {
        public string Html = "";
        public Task<byte[]> RenderHtmlToPdfAsync(RenderedDocumentBundle bundle, PdfRenderOptions? options = null, CancellationToken ct = default)
        {
            Html = bundle.IndexHtml;
            return Task.FromResult("%PDF-1.4"u8.ToArray());
        }
    }

    private static QbrPackController As(PlatformDbContext db, InMemoryStore store, IPdfRenderer pdf, string role)
        => new(new ServiceCollection().AddSingleton(db).BuildServiceProvider(), new InMemorySamSyncRepository(store), pdf)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, "me@example.test"), new Claim(ClaimTypes.Role, role)], "test")) },
            },
        };

    [Fact]
    public async Task Money_only_for_finance_roles_ORBIT_pack_sanitised_and_each_download_audited()
    {
        var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"qbr-{Guid.NewGuid():N}").Options);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso <b>" };
        db.Accounts.Add(account);
        db.AccountPlans.Add(new SamAccountPlan { AccountId = account.Id, QbrCadenceMonths = 3, QbrCadenceSetOn = today });
        db.DocumentSnapshots.Add(new DocumentSnapshot
        {
            Id = Guid.NewGuid(), SourceApp = "orbit", AccountId = account.Id, Title = "Contoso" + AccountPlans.ReviewPackTitleEnd,
            RenderedHtml = "<html><body><article class=\"pack\"><h1>Health 72</h1><script>alert(1)</script><img src=\"http://198.51.100.1/x.png\"></article></body></html>",
        });
        db.AccountSavings.Add(new SamAccountSaving { Id = Guid.NewGuid(), AccountId = account.Id, Title = "Trim", Kind = "HardSaving", Status = "Realised", RealisedValue = 1234, RealisedOn = today });
        db.DocumentThemes.Add(new DocumentTheme { Id = Guid.NewGuid(), Name = "Default", IsDefault = true, PrimaryColor = "#123456" });
        await db.SaveChangesAsync();
        var store = new InMemoryStore();
        store.Renewals.Add(new AccountRenewal { Id = "r1", AccountId = account.Id.ToString(), AccountName = "Contoso", EndDate = today.AddMonths(2).ToString("yyyy-MM-dd"), RenewalValue = 5000 });

        var support = new Capture();
        var result = Assert.IsType<FileContentResult>(await As(db, store, support, Roles.Support).Download(account.Id, default));
        Assert.Equal("application/pdf", result.ContentType);
        Assert.Contains("Contoso &lt;b&gt;", support.Html);
        Assert.Contains("Health 72", support.Html);
        Assert.DoesNotContain("<script", support.Html);
        Assert.DoesNotContain("198.51.100.1", support.Html);
        Assert.Contains("#123456", support.Html);
        Assert.Contains(today.AddMonths(3).ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB")), support.Html);
        Assert.DoesNotContain("Savings", support.Html);
        Assert.DoesNotContain("Renewals", support.Html);
        Assert.DoesNotContain("£", support.Html);

        var lead = new Capture();
        await As(db, store, lead, Roles.Lead).Download(account.Id, default);
        Assert.Contains("<h2>Savings</h2>", lead.Html);
        Assert.Contains("£1,234", lead.Html);
        Assert.Contains("Renewals in the next 12 months", lead.Html);
        Assert.Contains("£5,000", lead.Html);

        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "QbrPackDownloaded" && a.EntityId == account.Id));
        Assert.IsType<NotFoundResult>(await As(db, store, new Capture(), Roles.Lead).Download(Guid.NewGuid(), default));
    }

    [Fact]
    public void Theme_colour_must_be_plain_hex_and_licences_show_the_latest_point()
    {
        var c = new QbrPack.Content("A", new DateOnly(2027, 1, 1), null, null, null, null, null,
            [new LicencePublisherTrend("Made-up Soft", [new LicencePositionPoint("2026-12-01", 10, 12, 2), new LicencePositionPoint("2026-12-20", 15, 12, null)])], null, null);
        var html = QbrPack.Html(c, "red;}body{background:url(http://198.51.100.1)");
        Assert.DoesNotContain("198.51.100.1", html);
        Assert.Contains("#6b3f6b", html);
        Assert.Contains("No review pack has been saved in ORBIT yet", html);
        Assert.Contains("<td>Made-up Soft</td><td class=\"n\">15</td>", html);
        Assert.Equal("QBR pack Contoso Ltd", "QBR pack " + QbrPack.FileSafe("Contoso Ltd/\""));
    }
}
