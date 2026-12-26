using SamSyncOrbit.Documents;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class TechnicalPrerequisitesTemplateTests
{
    [Fact]
    public void RenderHtml_IncludesOnlySelectedOptions_AndExcludesUnselectedOnes()
    {
        var html = TechnicalPrerequisitesTemplate.RenderHtml(new TechnicalPrerequisitesInput(
            CustomerName: "Northbridge Financial Group",
            ProjectName: "Q4 Cloud Readiness",
            Reference: "ORD-91002",
            SowName: "SOW-2026-NB",
            Platform: "snow-atlas",
            Connectors: ["microsoft-365", "active-directory"],
            LocalComponents: ["inventory-gateway"],
            ConsultantName: "Alex Mercer",
            PreparedOn: new DateOnly(2026, 12, 20)));

        // Project, customer, SOW, and reference are clearly displayed
        Assert.Contains("Northbridge Financial Group", html);
        Assert.Contains("Q4 Cloud Readiness", html);
        Assert.Contains("ORD-91002", html);
        Assert.Contains("SOW-2026-NB", html);
        Assert.Contains("Alex Mercer", html);
        Assert.Contains("20 December 2026", html);

        // General guidance + selected platform/connectors/local components appear
        Assert.Contains("General Access &amp; Readiness", html);
        Assert.Contains("Snow Atlas", html);
        Assert.Contains("Microsoft 365", html);
        Assert.Contains("Active Directory", html);
        Assert.Contains("Inventory Gateway / SIM Server", html);

        // Unselected platforms, connectors, and local components do NOT appear
        Assert.DoesNotContain("Snow License Manager", html);
        Assert.DoesNotContain("Flexera One", html);
        Assert.DoesNotContain("Adobe Creative Cloud", html);
        Assert.DoesNotContain("ServiceNow", html);
        Assert.DoesNotContain("Microsoft Azure", html);
        Assert.DoesNotContain("Microsoft Intune", html);
        Assert.DoesNotContain("Endpoint Inventory Agents", html);
        Assert.DoesNotContain("Local SQL Server Database", html);
        Assert.DoesNotContain("Flexera Inventory Beacon", html);

        // Brand copy uses Sync, never SAMSync
        Assert.Contains("Sync", html);
        Assert.DoesNotContain("SAMSync", html);
    }

    [Fact]
    public void RenderHtml_WithNoOptionalSelections_OmitsPlatformConnectorAndLocalSections()
    {
        var html = TechnicalPrerequisitesTemplate.RenderHtml(new TechnicalPrerequisitesInput(
            CustomerName: "Contoso Ltd",
            ProjectName: "Initial Scoping",
            Reference: "PRJ-001"));

        Assert.Contains("General Access &amp; Readiness", html);
        Assert.DoesNotContain("Platform Prerequisites", html);
        Assert.DoesNotContain("Connector Prerequisites", html);
        Assert.DoesNotContain("Local Servers &amp; Applications", html);
    }

    [Fact]
    public void RenderHtml_HtmlEncodesMetadataAndRejectsUnsafeThemeColour()
    {
        var html = TechnicalPrerequisitesTemplate.RenderHtml(new TechnicalPrerequisitesInput(
            CustomerName: "Contoso <script>alert(1)</script>",
            ProjectName: "Project \"Alpha\" & <img onerror=alert(2)>",
            Reference: "REF<123>",
            SowName: "SOW<svg onload=alert(3)>",
            ConsultantName: "Bob <b onclick=x>",
            ThemePrimaryColor: "red;}body{background:url(http://198.51.100.1)"));

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<svg", html);
        Assert.DoesNotContain("<b onclick", html);
        Assert.DoesNotContain("198.51.100.1", html);

        Assert.Contains("Contoso &lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("Project &quot;Alpha&quot; &amp; &lt;img onerror=alert(2)&gt;", html);
        Assert.Contains("REF&lt;123&gt;", html);
        Assert.Contains("SOW&lt;svg onload=alert(3)&gt;", html);
        Assert.Contains("#6b3f6b", html);
    }

    [Fact]
    public void ValidationHelpers_RejectUnknownOptionsAndAcceptCatalogOptions()
    {
        Assert.True(TechnicalPrerequisitesTemplate.TryResolvePlatform("SLM", out var slm, out _));
        Assert.Equal("snow-license-manager", slm!.Key);

        Assert.False(TechnicalPrerequisitesTemplate.TryResolvePlatform("non-existent-platform", out _, out var platErr));
        Assert.NotNull(platErr);

        Assert.False(TechnicalPrerequisitesTemplate.TryResolveConnectors(["microsoft-365", "bad-connector"], out _, out var connErr));
        Assert.NotNull(connErr);

        Assert.False(TechnicalPrerequisitesTemplate.TryResolveLocalComponents(["bad-local"], out _, out var localErr));
        Assert.NotNull(localErr);

        Assert.Throws<ArgumentException>(() => TechnicalPrerequisitesTemplate.RenderHtml(new TechnicalPrerequisitesInput(
            CustomerName: "Contoso",
            ProjectName: "Test",
            Reference: "1",
            Connectors: ["bad-connector"])));
    }
}
