using SamSyncOrbit.Connectors.Catalog;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

public sealed class ConnectorDatasetCatalogTests
{
    [Fact]
    public void Catalog_ContainsAllRequiredPhase1Mappings()
    {
        Assert.Equal(12, ConnectorDatasetCatalog.All.Count);

        var snowCases = ConnectorDatasetCatalog.Find("ServiceNow", "cases");
        Assert.NotNull(snowCases);
        Assert.Equal("Bidirectional", snowCases!.Direction);
        Assert.Equal(("shared", "cases"), ConnectorDatasetCatalog.ResolveTarget("ServiceNow", "cases"));
        Assert.Contains(snowCases.FixedColumnMappings, m => m.SourceField == "sys_id" && m.TargetColumn == "servicenow_case_id");

        var atlasSummary = ConnectorDatasetCatalog.Find("SnowAtlas", "devices_summary");
        Assert.NotNull(atlasSummary);
        Assert.Equal(("orbit", "platform_checks"), ConnectorDatasetCatalog.ResolveTarget("SnowAtlas", "devices_summary"));
        Assert.Contains(atlasSummary!.FixedColumnMappings, m => m.TargetTable == "orbit.account_metrics_daily" && m.TargetColumn == "total_device_count");

        var atlasUsers = ConnectorDatasetCatalog.Find("SnowAtlas", "users");
        Assert.NotNull(atlasUsers);
        Assert.Equal(("shared", "contacts"), ConnectorDatasetCatalog.ResolveTarget("SnowAtlas", "users"));

        var slmCustomers = ConnectorDatasetCatalog.Find("SnowSLM", "customers");
        Assert.NotNull(slmCustomers);
        Assert.Contains(slmCustomers!.FixedColumnMappings, m => m.TargetTable == "samsync.master_servers");

        var aternity = ConnectorDatasetCatalog.Find("Aternity", "device_health");
        Assert.NotNull(aternity);
        Assert.Contains(aternity!.FixedColumnMappings, m => m.TargetTable == "orbit.signals");

        var flexera = ConnectorDatasetCatalog.Find("FlexeraOne", "inventory_summary");
        Assert.NotNull(flexera);
        Assert.Equal(("orbit", "account_metrics_daily"), ConnectorDatasetCatalog.ResolveTarget("FlexeraOne", "inventory_summary"));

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
}
