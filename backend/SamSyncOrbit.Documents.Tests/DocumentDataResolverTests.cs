using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

public class DocumentDataResolverTests
{
    private readonly DocumentDataResolver _resolver = new();

    [Fact]
    public void VariableCatalog_ContainsAll211LegacyFieldTagsAnd37SectionTags()
    {
        var catalog = DocumentDataResolver.GetVariableCatalog();

        Assert.Equal(211, DocumentDataResolver.AllLegacyFieldTags.Count);
        Assert.Equal(211, catalog.AllLegacyFieldTags.Count);
        Assert.Equal(37, DocumentDataResolver.AllLegacySectionTags.Count);
        Assert.Equal(37, catalog.AllLegacySectionTags.Count);

        var distinctFieldTags = new HashSet<string>(catalog.AllLegacyFieldTags, StringComparer.Ordinal);
        Assert.Equal(211, distinctFieldTags.Count);

        var catalogKeysAndAliases = new HashSet<string>(
            catalog.Variables.SelectMany(v => v.LegacyAliases.Append(v.Key)),
            StringComparer.OrdinalIgnoreCase);

        foreach (var tag in DocumentDataResolver.AllLegacyFieldTags)
        {
            Assert.Contains(tag, catalogKeysAndAliases);
        }
    }

    [Fact]
    public void ResolveFromModel_PreSeedsAndResolvesAll211LegacyTagsCaseInsensitively()
    {
        var sample = DocumentDataResolver.CreateSampleModelInput();
        // Populate remaining extra scalars so non-empty checks also work on key legacy tags
        foreach (var tag in DocumentDataResolver.AllLegacyFieldTags)
        {
            sample.ExtraScalars.TryAdd(tag, $"val-{tag}");
        }

        var ctx = _resolver.ResolveFromModel(sample);

        foreach (var tag in DocumentDataResolver.AllLegacyFieldTags)
        {
            Assert.True(ctx.Scalars.ContainsKey(tag), $"Missing legacy scalar '{tag}'");
            var exact = ctx.ResolveScalar(tag, "__MISSING__");
            var lower = ctx.ResolveScalar(tag.ToLowerInvariant(), "__MISSING__");
            var upper = ctx.ResolveScalar(tag.ToUpperInvariant(), "__MISSING__");

            Assert.NotEqual("__MISSING__", exact);
            Assert.Equal(exact, lower);
            Assert.Equal(exact, upper);
        }
    }

    [Theory]
    [InlineData("customer_name", "Customer_Name")]
    [InlineData("SLM_PortalAuthentication", "SLMPortalAuthentication")]
    [InlineData("Atlas_DataVisibilityBasedOnOrgStructure", "Atlas_DataVisibilityBasedOnOrganizationStructure")]
    [InlineData("Atlas_ExternalLicenseIDUnique", "Atlas_CheckIfExternalLicenseIDUnique")]
    public void ResolveFromModel_LegacyAliasPairsResolveIdenticallyCaseInsensitively(string primaryTag, string mirrorTag)
    {
        var input = new DocumentModelInput
        {
            CustomerName = "Contoso Health NHS Trust",
            PortalAuthMethod = "SAML 2.0 SSO"
        };
        input.ExtraScalars["Atlas_DataVisibilityBasedOnOrgStructure"] = "Org-Scoped";
        input.ExtraScalars["Atlas_ExternalLicenseIDUnique"] = "Enabled";

        var ctx = _resolver.ResolveFromModel(input);

        var primaryVal = ctx.ResolveScalar(primaryTag);
        var mirrorVal = ctx.ResolveScalar(mirrorTag);
        var lowerVal = ctx.ResolveScalar(primaryTag.ToLowerInvariant());
        var upperVal = ctx.ResolveScalar(mirrorTag.ToUpperInvariant());

        Assert.False(string.IsNullOrEmpty(primaryVal));
        Assert.Equal(primaryVal, mirrorVal);
        Assert.Equal(primaryVal, lowerVal);
        Assert.Equal(primaryVal, upperVal);
    }

    [Fact]
    public void ResolveFromModel_ResolvesMinHostsAutoDatacentreAndModernDotPathsAndCustomFields()
    {
        var input = DocumentDataResolver.CreateSampleModelInput("orbit");
        input.CustomFields["engagementOwner"] = "Jane Doe";
        input.CustomFields["slaTier"] = "Platinum";

        var ctx = _resolver.ResolveFromModel(input);

        Assert.Equal("2", ctx.ResolveScalar("SLM_MinimumHostsToAutoGenerateAsDataCentre"));
        Assert.Equal("2", ctx.ResolveScalar("slm_minimumhoststoautogenerateasdatacentre"));
        Assert.Equal(input.CustomerName, ctx.ResolveScalar("account.name"));
        Assert.Equal(input.CustomerName, ctx.ResolveScalar("customer_name"));
        Assert.Equal(input.DocumentTitle, ctx.ResolveScalar("document.title"));
        Assert.Equal("8500", ctx.ResolveScalar("account.deviceCount"));
        Assert.Equal("2027-03-31", ctx.ResolveScalar("account.renewalDate"));
        Assert.Equal("ORD-88241", ctx.ResolveScalar("project.orderRef"));
        Assert.Equal("Sam Taylor", ctx.ResolveScalar("consultant.name"));
        Assert.Equal("SAML 2.0 SSO", ctx.ResolveScalar("smacc.portalAuthentication"));
        Assert.Equal("https://slm.contoso-health.local", ctx.ResolveScalar("smacc.portalUrl"));
        Assert.Equal("SAML 2.0 SSO", ctx.ResolveScalar("atlas.portalAuthentication"));
        Assert.Equal("Entra ID OIDC", ctx.ResolveScalar("Atlas_PortalAuthentication"));
        Assert.Equal("5.39.0", ctx.ResolveScalar("Document_SIMVersion"));
        Assert.Equal("Enabled", ctx.ResolveScalar("Document_SMACCAutoUpdates"));
        Assert.Equal("Healthy", ctx.ResolveScalar("orbit.latestCheck.status"));
        Assert.Equal("91", ctx.ResolveScalar("orbit.metrics.techHealthScore"));
        Assert.Equal("88", ctx.ResolveScalar("orbit.metrics.engagementScore"));
        Assert.Equal("1", ctx.ResolveScalar("orbit.openSignalsCount"));
        Assert.Equal("Jane Doe", ctx.ResolveScalar("custom.engagementOwner"));
        Assert.Equal("Platinum", ctx.ResolveScalar("custom.slaTier"));
    }

    [Fact]
    public async Task ResolveAsync_AggregatesAcrossSamSyncSharedAndOrbitTables()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-resolver-{Guid.NewGuid():N}")
            .Options;

        await using var db = new PlatformDbContext(options);

        var accountId = Guid.NewGuid();
        var docId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var consultantId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        db.Accounts.Add(new SharedAccount
        {
            Id = accountId,
            Name = "Northwind BioLabs",
            AccountManager = "Alice Smith"
        });

        db.AccountProfiles.Add(new SamAccountProfile
        {
            AccountId = accountId,
            DeviceCount = 4200,
            NextRenewalDate = new DateOnly(2027, 6, 30)
        });

        db.Users.Add(new SharedUser
        {
            Id = consultantId,
            Email = "consultant@softcat.com",
            FullName = "Sam Taylor"
        });

        db.ConsultancyProjects.Add(new SamConsultancyProject
        {
            Id = projectId,
            AccountId = accountId,
            OrderRef = "ORD-99100",
            ProjectName = "SLM Healthcheck"
        });

        db.Documents.Add(new SamDocumentEntity
        {
            Id = docId,
            AccountId = accountId,
            ProjectId = projectId,
            ConsultantUserId = consultantId,
            DocumentName = "Northwind Annual Healthcheck",
            DocumentFormat = "Classic Snow Healthcheck",
            Status = "Draft",
            DocumentDate = new DateOnly(2026, 12, 14),
            InHoursDays = 2.0m,
            OutOfHoursDays = 1.0m,
            PortalUrl = "https://slm.northwind.local",
            PortalAuthMethod = "SAML 2.0",
            InventoriedDevices = 4150,
            CustomFieldsJson = """{"region":"UK-North"}""",
            SectionFlagsJson = """{"includeSnowServers":true}"""
        });

        db.Products.Add(new SharedProduct
        {
            Id = productId,
            ProductName = "Snow License Manager",
            ProductSet = "Snow",
            IsConnector = false
        });

        db.AccountProducts.Add(new SharedAccountProduct
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ProductId = productId,
            PassedPortalTest = true,
            PassedAggregationTest = true
        });

        db.MasterServers.Add(new SamMasterServer
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            LatestDocumentId = docId,
            ServerName = "NW-SLM-01",
            ServerPurpose = "SLM Application",
            AppVersion = "9.35.0",
            HwSpecRag = "Green",
            AppVersionRag = "Amber",
            OverallRag = "Amber",
            ServicesJson = """[{"purpose":"Snow Inventory","version":"6.9.2","rag":"Green"}]"""
        });

        db.DocumentRecommendations.Add(new SamDocumentRecommendation
        {
            Id = Guid.NewGuid(),
            DocumentId = docId,
            Severity = "High",
            Title = "Patch Inventory Server",
            Comment = "Upgrade to 6.10",
            SortOrder = 1
        });

        await using var orbit = OrbitDbContext.On(db);
        orbit.PlatformChecks.Add(new OrbitPlatformCheck
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            SourcePlatform = "SnowLicenseManager",
            Status = "Warning",
            CheckedAt = DateTimeOffset.UtcNow,
            StaleDeviceCount = 15,
            QuarantineCount = 4
        });

        orbit.Signals.Add(new OrbitSignal
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            SignalKey = "stale-agents",
            Title = "15 stale agents",
            Severity = "Amber",
            Status = "Open",
            DetectedAt = DateTimeOffset.UtcNow
        });

        orbit.AccountMetricsDaily.Add(new OrbitAccountMetricDaily
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            MetricDate = new DateOnly(2026, 12, 14),
            SourcePlatform = "SnowLicenseManager",
            TotalDeviceCount = 4200,
            ActiveDeviceCount = 4150,
            StaleDeviceCount = 15,
            TechHealthScore = 94.5m,
            EngagementScore = 89.0m
        });

        await OrbitDbContext.SaveChangesTogetherAsync(db, orbit);

        var ctx = await _resolver.ResolveAsync(db, new DocumentResolveRequest
        {
            DocumentId = docId,
            CustomFieldsOverride = new Dictionary<string, string> { ["overrideKey"] = "overrideVal" }
        });

        Assert.Equal("Northwind BioLabs", ctx.ResolveScalar("Customer_Name"));
        Assert.Equal("Northwind BioLabs", ctx.ResolveScalar("account.name"));
        Assert.Equal("Northwind Annual Healthcheck", ctx.ResolveScalar("document.title"));
        Assert.Equal("ORD-99100", ctx.ResolveScalar("project.orderRef"));
        Assert.Equal("3", ctx.ResolveScalar("Document_DaysProjected"));
        Assert.Equal("UK-North", ctx.ResolveScalar("custom.region"));
        Assert.Equal("overrideVal", ctx.ResolveScalar("custom.overrideKey"));
        Assert.Equal("Warning", ctx.ResolveScalar("orbit.latestCheck.status"));
        // The stored daily metric scores (94.5 / 89) are not ORBIT's, so they never reach a document.
        Assert.Equal("Not scored", ctx.ResolveScalar("orbit.metrics.techHealthScore"));
        Assert.Equal("Not scored", ctx.ResolveScalar("orbit.metrics.engagementScore"));
        Assert.Equal("1", ctx.ResolveScalar("orbit.openSignalsCount"));

        var servers = ctx.GetCollection("Rows_Server_Healthcheck");
        Assert.Single(servers);
        Assert.Equal("NW-SLM-01", servers[0].Get("Document_ServerName"));
        Assert.True(servers[0].NestedCollections.TryGetValue("Rows_ServerPurposeVersions", out var purposeVersions));
        Assert.Equal(2, purposeVersions.Count);
    }
}
