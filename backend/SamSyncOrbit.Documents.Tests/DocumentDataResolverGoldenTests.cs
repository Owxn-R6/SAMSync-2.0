using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSyncOrbit.Documents.Tests;

/// <summary>
/// Pins the whole resolved context (every scalar, flag, row, asset) so a refactor of the
/// resolver can't change generated documents unnoticed. Set UPDATE_GOLDEN=1 to rewrite the
/// files after an intended change, then review the diff.
/// </summary>
public class DocumentDataResolverGoldenTests
{
    private readonly DocumentDataResolver _resolver = new();

    [Theory]
    [InlineData("samsync")]
    [InlineData("orbit")]
    public void ResolveFromModel_SampleDocument_MatchesGolden(string sourceApp)
        => AssertGolden($"resolve-sample-{sourceApp}", _resolver.ResolveFromModel(FixedSample(sourceApp)));

    [Fact]
    public void ApplyTabContent_ThenResolve_MatchesGolden()
    {
        var input = FixedSample("samsync");
        DocumentDataResolver.ApplyTabContent(input, """
            {
              "currencies": [{"name":"EUR","description":"Euro","rate":1.17,"isBase":"No","currencyRag":"Amber","comment":"Monthly update"}],
              "agents": [{"agentName":"Mac agent","operatingSystem":"macOS","sslVerify":true,"installationsCount":"40"}],
              "recommendations": [
                {"severity":"Best practice","title":"Tidy users","comment":"Remove leavers"},
                {"severity":"","title":"","comment":""},
                {"severity":"Red","title":"Fix SIM","comment":"Connector failing"}
              ],
              "detailsOfWork": "Reviewed everything.",
              "orderReference": "ORD-1",
              "projectTasks": [{"taskName":"Kick-off","version":"1.0","taskStatus":"Done"}],
              "answers": {"scope": ["slm", "atlas"]}
            }
            """);
        AssertGolden("apply-tab-content", _resolver.ResolveFromModel(input));
    }

    [Fact]
    public async Task ResolveAsync_SeededDatabase_MatchesGolden()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-resolver-golden-{Guid.NewGuid():N}")
            .Options);
        var docId = await SeedAsync(db);

        var ctx = await _resolver.ResolveAsync(db, new DocumentResolveRequest
        {
            DocumentId = docId,
            CustomFieldsOverride = new Dictionary<string, string> { ["overrideKey"] = "overrideVal" },
            FlagsOverride = new Dictionary<string, bool> { ["includeUsers"] = false }
        });

        AssertGolden("resolve-async-db", ctx);
    }

    [Fact]
    public async Task ResolveAsync_NoDocumentOrAccount_UsesSample()
    {
        await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"doc-resolver-golden-{Guid.NewGuid():N}")
            .Options);

        var ctx = await _resolver.ResolveAsync(db, new DocumentResolveRequest { UseSampleDataIfMissing = true, SourceApp = "orbit" });

        Assert.Equal("Contoso Health NHS Trust", ctx.ResolveScalar("account.name"));
        Assert.Equal("Snow Atlas", ctx.ResolveScalar("account.platformType"));
    }

    // The sample stamps today's date and time on a few fields; pin them so the snapshot is stable.
    private static DocumentModelInput FixedSample(string sourceApp)
    {
        var input = DocumentDataResolver.CreateSampleModelInput(sourceApp);
        input.DocumentDate = "2026-12-14";
        input.ConsultantDate = "2026-12-14";
        input.Connectors[0].Fields["Document_LastRan"] = "2026-12-14 05:00";
        input.OrbitPlatformChecks[0].Fields["checkedAt"] = "2026-12-14 07:38";
        input.OrbitSignals[0].Fields["detectedAt"] = "2026-12-14";
        input.OrbitMetrics[0].Fields["metricDate"] = "2026-12-14";
        return input;
    }

    private static async Task<Guid> SeedAsync(PlatformDbContext db)
    {
        var accountId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var docId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var projectId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var consultantId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var productId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var connectorProductId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var excludedProductId = Guid.Parse("77777777-7777-7777-7777-777777777777");
        var platformLookupId = Guid.Parse("88888888-8888-8888-8888-888888888888");
        var when = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

        db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Northwind BioLabs", AccountManager = "Alice Smith" });
        db.LookupCatalog.Add(new SamLookupItem { Id = platformLookupId, DisplayName = "Snow Atlas" });
        db.AccountProfiles.Add(new SamAccountProfile
        {
            AccountId = accountId,
            DeviceCount = 4200,
            NextRenewalDate = new DateOnly(2027, 6, 30),
            PlatformLookupId = platformLookupId
        });
        db.Users.Add(new SharedUser { Id = consultantId, Email = "consultant@example.com", FullName = "Sam Taylor" });
        db.ConsultancyProjects.Add(new SamConsultancyProject { Id = projectId, AccountId = accountId, OrderRef = "ORD-99100", ProjectName = "SLM Healthcheck" });
        db.ConsultancyTasks.AddRange(
            new SamConsultancyTask { Id = Guid.NewGuid(), ProjectId = projectId, TaskName = "Review servers", EstimatedHours = 4, StatusCode = "Completed", CreatedAt = when },
            new SamConsultancyTask { Id = Guid.NewGuid(), DocumentId = docId, TaskName = "Write report", EstimatedHours = 0, StatusCode = "Open", CreatedAt = when.AddMinutes(1) });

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
            CustomFieldsJson = """{"region":"UK-North","Customer_Name":"ignored"}""",
            SectionFlagsJson = """{"includeSnowServers":true,"includeAgents":false,"bogus":"x"}""",
            SignoffJson = """{"Document_SIMVersion":"5.40","approved":true,"detailsOfWork":"Full review","projectTasks":[{"taskName":"Sign-off","version":"1.0","taskStatus":"Done"}]}""",
            AssessmentMetricsJson = """{"Licensed_Devices":4000,"SLMPortalAuthentication":"Okta","nested":{"a":1},"licensedDevices":4000}""",
            CurrenciesJson = """[{"currencyName":"GBP","rate":"1.0","base":"Yes"},{"name":"USD","rate":1.27,"rag":"Amber","comment":"Weekly"},"junk"]""",
            AgentsJson = """{"rows":[{"agentName":"Win","operatingSystem":"Windows","sslVerify":false}],"Document_AgentInstallationsCount":"900"}""",
            IncludedProductIdsJson = $"""["{productId}","{connectorProductId}"]"""
        });

        db.Products.AddRange(
            new SharedProduct { Id = productId, ProductName = "Snow License Manager", ProductSet = "Snow", IsConnector = false },
            new SharedProduct { Id = connectorProductId, ProductName = "SIM Microsoft 365", ProductSet = "Snow", IsConnector = true },
            new SharedProduct { Id = excludedProductId, ProductName = "Excluded product", ProductSet = "Snow" });
        db.AccountProducts.AddRange(
            new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = accountId, ProductId = productId, PassedPortalTest = true, PassedAggregationTest = false, OrderRef = "ORD-5", UpdatedAt = when },
            new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = accountId, ProductId = connectorProductId, PassedPortalTest = false, PassedAggregationTest = true, Schedule = "Daily", TestingNote = "Token renewed", UpdatedAt = when },
            new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = accountId, ProductId = excludedProductId, UpdatedAt = when });

        db.MasterServers.Add(new SamMasterServer
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            LatestDocumentId = docId,
            ServerName = "NW-SLM-01",
            ServerPurpose = "SLM Application",
            AppVersion = "9.35.0",
            OperatingSystem = "Windows Server 2022",
            CpuSpec = "4 vCPU",
            RamGb = 16,
            HwSpecRag = "Green",
            AppVersionRag = "Amber",
            OverallRag = "Amber",
            ServicesJson = """[{"purpose":"Snow Inventory","version":"6.9.2","rag":"Green"},{"serviceName":"SUS","status":"Degraded"},{"purpose":"SLM Application"}]"""
        });

        db.Contacts.AddRange(
            new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, FullName = "Bea Admin", Email = "bea@example.com", AccountPermission = "Administrator", ApplicationLastActiveAt = when },
            new SharedContact { Id = Guid.NewGuid(), AccountId = accountId, FullName = "Al User", SnowPortalUsername = "al.user", JobRole = "Analyst" });

        db.DocumentRecommendations.AddRange(
            new SamDocumentRecommendation { Id = Guid.NewGuid(), DocumentId = docId, Severity = "High", Title = "Patch Inventory Server", Comment = "Upgrade to 6.10", SortOrder = 1 },
            new SamDocumentRecommendation { Id = Guid.NewGuid(), DocumentId = docId, Severity = "Best practice", Title = "Tidy users", Comment = "Remove leavers", SortOrder = 2 });

        await using var orbit = OrbitDbContext.On(db);
        orbit.PlatformChecks.Add(new OrbitPlatformCheck
        {
            Id = Guid.NewGuid(), AccountId = accountId, SourcePlatform = "SnowLicenseManager", Status = "Warning",
            CheckedAt = when, StaleDeviceCount = 15, QuarantineCount = 4
        });
        orbit.Signals.AddRange(
            new OrbitSignal { Id = Guid.NewGuid(), AccountId = accountId, SignalKey = "stale-agents", Title = "15 stale agents", Severity = "Amber", Status = "Open", DetectedAt = when },
            new OrbitSignal { Id = Guid.NewGuid(), AccountId = accountId, SignalKey = "old", Title = "Old", Severity = "Green", Status = "Resolved", DetectedAt = when.AddDays(-5) });
        orbit.AccountMetricsDaily.Add(new OrbitAccountMetricDaily
        {
            Id = Guid.NewGuid(), AccountId = accountId, MetricDate = new DateOnly(2026, 12, 14), SourcePlatform = "SnowLicenseManager",
            TotalDeviceCount = 4200, ActiveDeviceCount = 4150, StaleDeviceCount = 15, TechHealthScore = 94.5m, EngagementScore = 89.0m
        });
        db.DocumentAssets.Add(new DocumentAsset
        {
            Id = Guid.Parse("99999999-9999-9999-9999-999999999999"), AssetKey = "customer-logo", Name = "Customer logo",
            ContentType = "image/png", ContentBytes = [1, 2, 3]
        });

        await OrbitDbContext.SaveChangesTogetherAsync(db, orbit);
        return docId;
    }

    private static void AssertGolden(string name, DocumentRenderContext ctx, [CallerFilePath] string thisFile = "")
    {
        var actual = Snapshot(ctx);
        var path = Path.Combine(Path.GetDirectoryName(thisFile)!, "Golden", name + ".txt");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1" || !File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            Assert.Fail($"Golden file written to {path}; review it and run the tests again.");
        }

        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual);
    }

    private static string Snapshot(DocumentRenderContext ctx)
    {
        var sb = new StringBuilder();
        sb.Append("[scalars]\n");
        foreach (var kv in ctx.Scalars.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append($"{kv.Key}={kv.Value}\n");
        sb.Append("[flags]\n");
        foreach (var kv in ctx.Flags.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append($"{kv.Key}={kv.Value}\n");
        sb.Append("[customFields]\n");
        foreach (var kv in ctx.CustomFields.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append($"{kv.Key}={kv.Value}\n");
        sb.Append("[answers]\n");
        foreach (var kv in ctx.Answers.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append($"{kv.Key}={string.Join("|", kv.Value)}\n");
        sb.Append("[recommendations]\n");
        foreach (var r in ctx.Recommendations) sb.Append($"{r.SortOrder}|{r.Severity}|{r.Title}|{r.Comment}\n");
        sb.Append("[collections]\n");
        foreach (var kv in ctx.Collections.OrderBy(k => k.Key, StringComparer.Ordinal)) AppendRows(sb, kv.Key, kv.Value, "");
        sb.Append("[assets]\n");
        foreach (var kv in ctx.Assets.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var a = kv.Value;
            sb.Append($"{kv.Key}={a.Id}|{a.AssetKey}|{a.Name}|{a.ContentType}|{a.Bytes.Length}|{Convert.ToHexString(SHA256.HashData(a.Bytes))[..16]}\n");
        }
        return sb.ToString();
    }

    private static void AppendRows(StringBuilder sb, string key, IReadOnlyList<DocumentRowContext> rows, string indent)
    {
        sb.Append($"{indent}{key} ({rows.Count})\n");
        for (var i = 0; i < rows.Count; i++)
        {
            sb.Append($"{indent}  #{i}\n");
            foreach (var f in rows[i].Fields.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.Append($"{indent}    {f.Key}={f.Value}\n");
            foreach (var n in rows[i].NestedCollections.OrderBy(k => k.Key, StringComparer.Ordinal)) AppendRows(sb, n.Key, n.Value, indent + "    ");
        }
    }
}
