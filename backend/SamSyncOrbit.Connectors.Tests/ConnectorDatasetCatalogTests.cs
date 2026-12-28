using SamSyncOrbit.Connectors.Catalog;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class ConnectorDatasetCatalogTests
{
    // ORBIT shows each customer's ServiceNow primary contact first, so the accounts import asks for it by default (18 Dec 2026)
    [Fact]
    public void ServiceNowAccounts_AskForThePrimaryContact()
    {
        var accounts = ConnectorDatasetCatalog.Find("ServiceNow", "accounts");
        Assert.NotNull(accounts);
        Assert.Contains("primary_contact", accounts!.AvailableFields);
        Assert.Contains("primary_contact", ConnectorDatasetCatalog.ResolveSelectedFields("ServiceNow", "accounts", null));
        Assert.Contains("primary_contact", ConnectorDatasetCatalog.ResolveSelectedFields("ServiceNow", "accounts", ["sys_id", "primary_contact"]));
    }

    [Fact]
    public void Catalog_ContainsAllRequiredPhase1Mappings()
    {
        Assert.Equal(12, ConnectorDatasetCatalog.All.Count);

        var snowCases = ConnectorDatasetCatalog.Find("ServiceNow", "cases");
        Assert.NotNull(snowCases);
        Assert.Equal("Bidirectional", snowCases!.Direction);
        Assert.Equal(("shared", "cases"), ConnectorDatasetCatalog.ResolveTarget("ServiceNow", "cases"));
        Assert.Contains(snowCases.FixedColumnMappings, m => m.SourceField == "sys_id" && m.TargetColumn == "servicenow_case_id");

        // Snow Atlas reads one dataset: ORBIT's technical health reading. The old fictional tenants/devices_summary/users endpoints are gone
        var atlasHealth = ConnectorDatasetCatalog.Find("SnowAtlas", SnowAtlasDatasets.TechnicalHealth);
        Assert.NotNull(atlasHealth);
        Assert.Equal(("orbit", "platform_checks"), ConnectorDatasetCatalog.ResolveTarget("SnowAtlas", "technical_health"));
        // Stored as read for ORBIT to score: nothing goes to the daily score or signals from here
        Assert.Contains(atlasHealth!.FixedColumnMappings, m => m.TargetTable == "orbit.platform_checks" && m.TargetColumn == "detail_json");
        Assert.DoesNotContain(atlasHealth.FixedColumnMappings, m => m.TargetTable is "orbit.account_metrics_daily" or "orbit.signals");
        Assert.Single(ConnectorDatasetCatalog.GetForPlatform("SnowAtlas"));
        Assert.Null(ConnectorDatasetCatalog.Find("SnowAtlas", "users"));

        var slmCustomers = ConnectorDatasetCatalog.Find("SnowSLM", "customers");
        Assert.NotNull(slmCustomers);
        Assert.Contains(slmCustomers!.FixedColumnMappings, m => m.TargetTable == "samsync.master_servers");

        var slmHealth = ConnectorDatasetCatalog.Find("SnowSLM", SnowSlmDatasets.TechnicalHealth);
        Assert.NotNull(slmHealth);
        Assert.Equal(("orbit", "platform_checks"), ConnectorDatasetCatalog.ResolveTarget("SnowSLM", "technical_health"));
        Assert.Contains(slmHealth!.FixedColumnMappings, m => m.TargetTable == "orbit.platform_checks" && m.TargetColumn == "detail_json");
        Assert.Null(ConnectorDatasetCatalog.Find("SnowSLM", "health_metrics"));

        var aternity = ConnectorDatasetCatalog.Find("Aternity", "device_health");
        Assert.NotNull(aternity);
        Assert.Contains(aternity!.FixedColumnMappings, m => m.TargetTable == "orbit.signals");

        var flexera = ConnectorDatasetCatalog.Find("FlexeraOne", "inventory_summary");
        Assert.NotNull(flexera);
        Assert.Equal(("orbit", "account_metrics_daily"), ConnectorDatasetCatalog.ResolveTarget("FlexeraOne", "inventory_summary"));

        var releaseNotes = ConnectorDatasetCatalog.Find("FlexeraDocs", "release_notes");
        Assert.NotNull(releaseNotes);
        Assert.Equal("Inbound", releaseNotes!.Direction);
        Assert.Equal(("shared", "vendor_release_notes"), ConnectorDatasetCatalog.ResolveTarget("FlexeraDocs", "release_notes"));
        Assert.Equal("url", releaseNotes.NaturalKey);

        var custom = ConnectorDatasetCatalog.Find("CustomRest", "records");
        Assert.NotNull(custom);
        Assert.Equal(("shared", "connector_records"), ConnectorDatasetCatalog.ResolveTarget("CustomRest", "records"));

        var graph = ConnectorDatasetCatalog.Find("MicrosoftGraph", "users_presence");
        Assert.NotNull(graph);
        Assert.Equal("LiveReadOnly", graph!.Direction);
        Assert.Empty(graph.FixedColumnMappings);
    }

    [Fact]
    public void ResolveSelectedFields_FiltersUnknownFieldsAndPreservesDefaults()
    {
        var filtered = ConnectorDatasetCatalog.ResolveSelectedFields("ServiceNow", "accounts", ["sys_id", "name", "not_a_real_field"]);
        Assert.Equal(["sys_id", "name"], filtered);

        var defaults = ConnectorDatasetCatalog.ResolveSelectedFields("ServiceNow", "accounts", null);
        Assert.Contains("sys_updated_on", defaults);
    }

    [Theory]
    [InlineData("https://uksouth.snowsoftware.io", true)]
    [InlineData("https://westeurope.snowsoftware.io/", true)]
    [InlineData("https://made-up-atlas.invalid", true)]
    [InlineData("https://evil.example/uksouth.snowsoftware.io", false)]
    [InlineData("https://uksouth.snowsoftware.io.evil.example", false)]
    [InlineData("http://uksouth.snowsoftware.io", false)]
    [InlineData("https://uksouth.snowsoftware.io/api", false)]
    [InlineData("https://user:pw@uksouth.snowsoftware.io", false)]
    [InlineData("", false)]
    public void SnowAtlasRegions_OnlyAllowTheRegionAddresses(string baseUrl, bool allowed)
    {
        Assert.Equal(allowed, SnowAtlasRegions.IsAllowedBaseUrl(baseUrl));
    }

    [Theory]
    [InlineData("t-contoso", true)]
    [InlineData("a1.b_c-d", true)]
    [InlineData("x", false)]
    [InlineData("../tenants", false)]
    [InlineData("t contoso", false)]
    [InlineData("t%2Fcontoso", false)]
    public void SnowAtlasRegions_TenantIdRule_MatchesOrbit(string tenant, bool valid)
    {
        Assert.Equal(valid, SnowAtlasRegions.IsValidTenantId(tenant));
    }
}
