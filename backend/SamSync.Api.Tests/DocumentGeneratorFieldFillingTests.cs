using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.Documents;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// A document saved from the SAMSync tabs must fill the PDF template's tags.
/// The tabs are stored under the frontend's names (smaccSettings.adDeviceDiscovery,
/// agents[].agentName, overviewLicensedDevices, detailsOfWork ...), and the template
/// uses the PowerApps tag names (SLM_AD_DeviceDiscovery, Agent_ConfigName,
/// Licensed_Devices, Document_ProjectComments ...). These tests save a document the
/// way the frontend does and run the real generator over it.
/// </summary>
public sealed class DocumentGeneratorFieldFillingTests
{
    private const string Actor = "consultant@example.test";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static string SnowDocumentJson(Guid accountId) => $$"""
        {
          "documentName": "Contoso Pharma Q4 Healthcheck",
          "accountId": "{{accountId}}",
          "documentDate": "2026-11-06",
          "status": "Draft",
          "format": "Classic Snow Healthcheck",
          "daysInBusinessHours": 3,
          "daysOutOfHours": 0.5,
          "orderReference": "ORD-91306",
          "purchaseOrderNumber": "PO-CP-2231",
          "scopeOfWorkName": "Q4 Healthcheck",
          "detailsOfWork": "Reviewed connectors and licence positions.",
          "generatedFileName": "Contoso Pharma - Healthcheck.pdf",
          "sections": {
            "includeSignOff": true, "includeCustomerOverview": true, "includeSnowServers": false,
            "includeSmaccSettings": true, "includeAtlasPlatformSettings": false, "includeCurrencyManagement": true,
            "includeSimConnectors": false, "includeUsers": false, "includeSnowAgents": true,
            "includeAdditionalModules": false, "includeHealthcheckAdvice": true, "includePlatformUtilisation": false
          },
          "projectTasks": [
            { "id": "t1", "taskName": "Kick-off call", "version": "1.0", "taskStatus": "Completed" },
            { "id": "t2", "taskName": "SMACC review", "version": "9.4", "taskStatus": "Ongoing" }
          ],
          "overviewInventoriedDevices": 4820,
          "overviewLicensedDevices": 4000,
          "overviewRenewalDate": "2027-03-31",
          "overviewSupportCases12M": 7,
          "recommendations": [
            { "id": "r1", "severity": "PRIORITY IMPROVEMENTS REQUIRED", "comment": "Microsoft 365 connector failing. Re-authorise it." }
          ],
          "currencies": [
            { "id": "c1", "currencyName": "GBP", "description": "Pound sterling", "currencyRate": 1, "isBaseCurrency": true, "healthcheckState": "Green", "comment": "" }
          ],
          "agents": [
            { "id": "a1", "agentName": "Windows agent", "operatingSystem": "Windows", "endpointAddress": "https://ingest.example.test", "agentVersion": "7.2.1", "loggingLevel": "Info", "cloudAppMetering": true },
            { "id": "a2", "agentName": "Linux agent", "operatingSystem": "Linux", "endpointAddress": "https://ingest2.example.test", "agentVersion": "7.0.0", "loggingLevel": "Debug", "cloudAppMetering": false }
          ],
          "smaccSettings": {
            "portalUrl": "https://contoso.snowsoftware.io",
            "portalAuthMethod": "User Accounts",
            "adDeviceDiscovery": true,
            "adUserDiscovery": false,
            "adDiscoveryPeriodDays": 7,
            "cloudAppMetering": true,
            "complianceCleanupActive": true,
            "complianceCleanupMonths": 12,
            "deviceQuarantineActive": true,
            "deviceQuarantineDays": 60,
            "deviceQuarantineDeleteActive": false,
            "deviceQuarantineDeleteDays": 120,
            "userQuarantineActive": true,
            "userQuarantineDays": 45,
            "userQuarantineDeleteActive": true,
            "userQuarantineDeleteDays": 365,
            "quarantineAction": "Archive"
          },
          "atlasSettings": {
            "portalAuthMethod": "SSO",
            "externalAccess": "Disabled",
            "saveIncompleteLicenses": true,
            "licenseExternalIdUsed": false,
            "allowlistFileExtensions": ".exe,.msi",
            "denylistFileExtensions": ".tmp",
            "enableAtlassianIntegration": true,
            "adDiscoveryPeriodDays": 14,
            "deviceQuarantineDays": 30,
            "deviceQuarantineDeleteAction": "Delete",
            "deviceQuarantineDeleteActive": true,
            "daysBeforeRemovingInactiveDatacentres": 90,
            "userQuarantineDays": 31,
            "userQuarantineDeleteDays": 181,
            "userQuarantineDeleteActive": false,
            "historicSoftwareUsageMeteringMonths": 6
          }
        }
        """;

    private static async Task<(PlatformDbContext Db, Guid DocumentId)> SaveDocumentAsync()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-fill-{Guid.NewGuid():N}")
            .Options;
        var db = new PlatformDbContext(options);
        var accountId = Guid.NewGuid();
        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso Pharma" });
        await db.SaveChangesAsync();

        var repo = new PostgresSamSyncRepository(db, new StubMessageBus(), new NoOpOutboundSyncDispatcher());
        var doc = JsonSerializer.Deserialize<SamDocument>(SnowDocumentJson(accountId), Web)!;
        var created = await repo.CreateDocumentAsync(doc, Actor);
        db.ChangeTracker.Clear();
        return (db, Guid.Parse(created.Id));
    }

    private static async Task<DocumentRenderContext> ResolveAsync()
    {
        var (db, docId) = await SaveDocumentAsync();
        await using var _ = db;
        return await new DocumentDataResolver().ResolveAsync(db, new DocumentResolveRequest { DocumentId = docId });
    }

    [Fact]
    public async Task Smacc_settings_fill_the_SLM_tags()
    {
        var ctx = await ResolveAsync();

        Assert.Equal("https://contoso.snowsoftware.io", ctx.ResolveScalar("SLM_PortalURL"));
        Assert.Equal("User Accounts", ctx.ResolveScalar("SLM_PortalAuthentication"));
        Assert.Equal("User Accounts", ctx.ResolveScalar("SLMPortalAuthentication"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_AD_DeviceDiscovery"));
        Assert.Equal("Disabled", ctx.ResolveScalar("SLM_AD_UserDiscovery"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_AD_Discovery"));
        Assert.Equal("7 days", ctx.ResolveScalar("SLM_AD_DiscoveryPeriod"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_CloudMetering"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_ComplianceCleanup_Active"));
        Assert.Equal("12", ctx.ResolveScalar("SLM_ComplianceCleanup_Months"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_Quarantine_Active"));
        Assert.Equal("60", ctx.ResolveScalar("SLM_Quarantine_Days"));
        Assert.Equal("Disabled", ctx.ResolveScalar("SLM_Quarantine_DeleteActive"));
        Assert.Equal("120", ctx.ResolveScalar("SLM_Quarantine_DeleteDays"));
        Assert.Equal("Archive", ctx.ResolveScalar("SLM_Quarantine_DeleteAction"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_DeviceQuarantine_Active"));
        Assert.Equal("60", ctx.ResolveScalar("SLM_DeviceQuarantine_Days"));
        Assert.Equal("Archive", ctx.ResolveScalar("SLM_DeviceQuarantine_ManagementAction"));
        Assert.Equal("120", ctx.ResolveScalar("SLM_DeviceQuarantine_ManagementActionDays"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_UserQuarantine_Active"));
        Assert.Equal("45", ctx.ResolveScalar("SLM_UserQuarantine_Days"));
        Assert.Equal("Enabled", ctx.ResolveScalar("SLM_UserQuarantine_DeleteActive"));
        Assert.Equal("365", ctx.ResolveScalar("SLM_UserQuarantine_DeleteDays"));
    }

    [Fact]
    public async Task Atlas_settings_fill_the_Atlas_tags()
    {
        var ctx = await ResolveAsync();

        Assert.Equal("SSO", ctx.ResolveScalar("Atlas_PortalAuthentication"));
        Assert.Equal("Disabled", ctx.ResolveScalar("Atlas_ExternalAccessEnabled"));
        Assert.Equal("Enabled", ctx.ResolveScalar("Atlas_SaveIncompleteLicenses"));
        Assert.Equal("Disabled", ctx.ResolveScalar("Atlas_ExternalLicenseIDUnique"));
        Assert.Equal("Disabled", ctx.ResolveScalar("Atlas_CheckIfExternalLicenseIDUnique"));
        Assert.Equal(".exe,.msi", ctx.ResolveScalar("Atlas_AllowlistFileExtensions"));
        Assert.Equal(".tmp", ctx.ResolveScalar("Atlas_DenylistFileExtensions"));
        Assert.Equal("14 days", ctx.ResolveScalar("Atlas_ADDiscoveryPeriod"));
        Assert.Equal("30", ctx.ResolveScalar("Atlas_DeviceQuarantineDays"));
        Assert.Equal("Delete", ctx.ResolveScalar("Atlas_DeviceQuarantineDeleteAction"));
        Assert.Equal("Enabled", ctx.ResolveScalar("Atlas_DeviceQuarantineDeleteActive"));
        Assert.Equal("90", ctx.ResolveScalar("Atlas_DaysBeforeRemovingInactiveDatacenters"));
        Assert.Equal("31", ctx.ResolveScalar("Atlas_UserQuarantineDays"));
        Assert.Equal("181", ctx.ResolveScalar("Atlas_UserQuarantineDeleteDays"));
        Assert.Equal("Disabled", ctx.ResolveScalar("Atlas_UserQuarantineDeleteActive"));
        Assert.Equal("6 months", ctx.ResolveScalar("Atlas_HistoricSoftwareUsageMetering"));
    }

    [Fact]
    public async Task Agents_fill_the_agent_table_columns_and_tags()
    {
        var ctx = await ResolveAsync();

        var agents = ctx.GetCollection("agent_rows");
        Assert.Equal(2, agents.Count);
        Assert.Equal("Windows agent", agents[0].Get("Document_AgentName"));
        Assert.Equal("7.2.1", agents[0].Get("Document_SupportedAgentValue"));
        Assert.Equal("Windows", agents[0].Get("Agent_OS_Name"));
        Assert.Equal("Windows agent", agents[0].Get("Agent_ConfigName"));
        Assert.Equal("https://ingest.example.test", agents[0].Get("Agent_EndpointAddress"));
        Assert.Equal("Info", agents[0].Get("Agent_LoggingLevel"));
        Assert.Equal("Enabled", agents[0].Get("Agent_SaaSMetering"));
        Assert.Equal("Disabled", agents[1].Get("Agent_SaaSMetering"));

        // The single-agent configuration table reads the first agent as scalars.
        Assert.Equal("Windows", ctx.ResolveScalar("Agent_OS_Name"));
        Assert.Equal("https://ingest.example.test", ctx.ResolveScalar("Agent_EndpointAddress"));
    }

    [Fact]
    public async Task Sign_off_and_overview_tabs_fill_their_tags()
    {
        var ctx = await ResolveAsync();

        Assert.Equal("Reviewed connectors and licence positions.", ctx.ResolveScalar("Document_ProjectComments"));
        Assert.Equal("ORD-91306", ctx.ResolveScalar("project.orderRef"));
        Assert.Equal("3.5", ctx.ResolveScalar("Document_DaysProjected"));
        Assert.Equal("4820", ctx.ResolveScalar("Inventoried_Devices"));
        Assert.Equal("4000", ctx.ResolveScalar("Licensed_Devices"));
        Assert.Equal("83%", ctx.ResolveScalar("License_Completeness"));
        Assert.Equal("2027-03-31", ctx.ResolveScalar("Renewal_Date"));
        Assert.Equal("7", ctx.ResolveScalar("Support_Cases"));

        var tasks = ctx.GetCollection("Rows_ProjectChecklist_Tasks");
        Assert.Equal(2, tasks.Count);
        Assert.Equal("Kick-off call", tasks[0].Get("Document_Task"));
        Assert.Equal("1.0", tasks[0].Get("Document_TaskVersion"));
        Assert.Equal("Completed", tasks[0].Get("status"));

        // Nested settings objects are mapped onto tags, never dumped as raw JSON.
        Assert.DoesNotContain(ctx.Scalars.Values, v => v.TrimStart().StartsWith('{') || v.TrimStart().StartsWith('['));
    }

    [Fact]
    public async Task Currencies_and_advice_still_fill_their_tables()
    {
        var ctx = await ResolveAsync();

        var currencies = ctx.GetCollection("Rows_Currency_Healthcheck");
        Assert.Equal("GBP", Assert.Single(currencies).Get("Document_CurrencyName"));
        Assert.Equal("Yes", currencies[0].Get("Document_CurrencyBase"));
        Assert.Equal("High", Assert.Single(ctx.Recommendations).Severity);
    }

    [Fact]
    public async Task Rendered_healthcheck_shows_the_tab_values()
    {
        var ctx = await ResolveAsync();
        var bundle = DefaultPowerAppsTemplateSeeder.BuildDefaultSeedData();
        var template = bundle.Templates.First(t => t.Name == "Classic Snow Healthcheck");
        var schema = DocumentSchemaJson.DeserializeTemplate(template.SchemaJson);

        var html = new DocumentHtmlRenderer().Render(schema, bundle.DefaultTheme, ctx).IndexHtml;

        Assert.Contains("User Accounts", html);
        Assert.Contains("Reviewed connectors and licence positions.", html);
        Assert.Contains("Windows agent", html);
        Assert.Contains("83%", html);
        Assert.DoesNotContain("{{", html);
    }

    private sealed class StubMessageBus : IMessageBus
    {
        public Task PublishAsync(string sourceApp, string eventType, object payload, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
