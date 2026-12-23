using System.Globalization;

namespace SamSyncOrbit.Documents;

/// <summary>Turns a document model into the scalars, flags, rows and assets the renderer reads.</summary>
internal static class DocumentContextBuilder
{
    public static DocumentRenderContext Build(DocumentModelInput input)
    {
        var ctx = new DocumentRenderContext();

        // 1. Pre-seed ALL 211 legacy tags so every lookup resolves cleanly without missing keys
        foreach (var tag in DocumentVariableCatalog.AllLegacyFieldTags)
        {
            ctx.Scalars[tag] = string.Empty;
        }

        // 2. Populate core document, account, project, consultant fields
        var totalDays = input.InHoursDays + input.OutOfHoursDays;
        var totalDaysStr = totalDays.ToString("0.##", CultureInfo.InvariantCulture);

        SetScalar(ctx, input.DocumentTitle, "document_title", "document.title", "Document_Header");
        SetScalar(ctx, input.DocumentDate, "document_date", "document.date", "Document_ConsultantDate");
        SetScalar(ctx, input.DocumentStatus, "document_status", "document.status");
        SetScalar(ctx, input.DocumentVersion, "document_version", "document.version");
        SetScalar(ctx, input.DocumentFormat, "document.format", "document.type");
        SetScalar(ctx, input.Sensitivity, "document_sensitivity", "document.sensitivity");
        SetScalar(ctx, input.IntroductionText, "Document_Introduction", "introduction_text", "document.introduction");
        SetScalar(ctx, input.DocumentId?.ToString() ?? string.Empty, "document.id");

        SetScalar(ctx, input.CustomerName, "Customer_Name", "customer_name", "account.name");
        SetScalar(ctx, input.PlatformType, "Platform_Type", "account.platformType");
        SetScalar(ctx, input.AccountManager, "account.accountManager");
        SetScalar(ctx, input.DeviceCount.ToString(CultureInfo.InvariantCulture), "Device_Count", "account.deviceCount");
        SetScalar(ctx, input.RenewalDate, "Renewal_Date", "RenewalDate", "account.renewalDate");
        SetScalar(ctx, input.AccountId?.ToString() ?? string.Empty, "account.id");

        SetScalar(ctx, input.ConsultantName, "consultant_name", "Document_ConsultantName", "consultant.name");
        SetScalar(ctx, string.IsNullOrWhiteSpace(input.ConsultantDate) ? input.DocumentDate : input.ConsultantDate, "Document_ConsultantDate", "consultant.date");
        SetScalar(ctx, string.IsNullOrWhiteSpace(input.ConsultantSignature) ? input.ConsultantName : input.ConsultantSignature, "Document_ConsultantSignature", "consultant.signature");
        SetScalar(ctx, input.ProjectOrderRef, "project.orderRef");
        SetScalar(ctx, totalDaysStr, "Document_DaysProjected", "project.daysProjected");
        SetScalar(ctx, input.ActualDates, "Document_DatesActual", "project.datesActual");
        SetScalar(ctx, input.ProjectComments, "Document_ProjectComments", "ProjectComments", "project.comments");

        // 3. Portal & Assessment Metrics
        SetScalar(ctx, input.PortalUrl, "SLM_PortalURL", "smacc.portalUrl", "atlas.portalUrl");
        SetScalar(ctx, input.PortalAuthMethod, "SLM_PortalAuthentication", "SLMPortalAuthentication", "Atlas_PortalAuthentication", "smacc.portalAuthentication", "atlas.portalAuthentication");

        SetScalar(ctx, input.InventoriedDevices.ToString(CultureInfo.InvariantCulture), "Inventoried_Devices", "Document_InventoriedDevicesCount", "TotalInventory", "account.inventoriedDevices");
        SetScalar(ctx, input.LicensedDevices.ToString(CultureInfo.InvariantCulture), "Licensed_Devices", "TotalLicensed", "account.licensedDevices");
        SetScalar(ctx, input.LicenseCompleteness, "License_Completeness", "account.licenseCompleteness");
        SetScalar(ctx, input.CompliantApplications.ToString(CultureInfo.InvariantCulture), "Document_CompliantApplicationsCount");
        SetScalar(ctx, input.OverlicensedApplications.ToString(CultureInfo.InvariantCulture), "Document_OverLicensedApplicationsCount");
        SetScalar(ctx, input.UnderlicensedApplications.ToString(CultureInfo.InvariantCulture), "Document_UnderLicensedApplicationsCount");
        SetScalar(ctx, input.SupportCases12m.ToString(CultureInfo.InvariantCulture), "Support_Cases", "account.supportCases12m");

        // 4. First product/server/agent/currency/task/user/connector scalar projections for single-row legacy tags
        if (input.Products.Count > 0)
        {
            var p0 = input.Products[0];
            SetScalar(ctx, p0.Get("ProductName"), "ProductName", "Product");
            SetScalar(ctx, p0.Get("Product_State"), "Product_State", "ProductState");
        }

        if (input.Tasks.Count > 0)
        {
            var t0 = input.Tasks[0];
            SetScalar(ctx, t0.Get("Document_Task"), "Document_Task");
            SetScalar(ctx, t0.Get("Document_TaskVersion"), "Document_TaskVersion");
        }

        if (input.Servers.Count > 0)
        {
            var s0 = input.Servers[0];
            SetScalar(ctx, s0.Get("Document_ServerName"), "Document_ServerName");
            SetScalar(ctx, s0.Get("Document_ServerPurpose"), "Document_ServerPurpose", "ServerUse");
            SetScalar(ctx, s0.Get("Document_ApplicationVersion"), "Document_ApplicationVersion", "Document_ServerApplicationVersion", "ServerAppVersion");
            SetScalar(ctx, s0.Get("Document_OperatingSystem"), "Document_OperatingSystem", "ServerOS");
            SetScalar(ctx, s0.Get("Document_vCPU"), "Document_vCPU", "ServerCPU");
            SetScalar(ctx, s0.Get("Document_RAM"), "Document_RAM", "ServerRAM");
            SetScalar(ctx, s0.Get("Document_DriveStorage"), "Document_DriveStorage", "ServerStorage");
            SetScalar(ctx, s0.Get("Document_ServerSpecifications"), "Document_ServerSpecifications");
            SetScalar(ctx, s0.Get("Document_ServerSpecificationRAG", "Green"), "Document_ServerSpecificationRAG");
            SetScalar(ctx, s0.Get("Document_ServerSpecificationsComment"), "Document_ServerSpecificationsComment");
            SetScalar(ctx, s0.Get("Document_ServerVersionComment"), "Document_ServerVersionComment");
        }

        if (input.Currencies.Count > 0)
        {
            var c0 = input.Currencies[0];
            SetScalar(ctx, c0.Get("Document_CurrencyName"), "Document_CurrencyName");
            SetScalar(ctx, c0.Get("Document_CurrencyDescription"), "Document_CurrencyDescription");
            SetScalar(ctx, c0.Get("Document_CurrencyRate"), "Document_CurrencyRate");
            SetScalar(ctx, c0.Get("Document_CurrencyBase"), "Document_CurrencyBase");
            SetScalar(ctx, c0.Get("Document_CurrencyRAG", "Green"), "Document_CurrencyRAG", "Document_RAGColour");
            SetScalar(ctx, c0.Get("Document_Comment"), "Document_Comment");
        }

        if (input.Users.Count > 0)
        {
            var u0 = input.Users[0];
            SetScalar(ctx, u0.Get("users_username"), "users_username");
            SetScalar(ctx, u0.Get("users_role"), "users_role");
            SetScalar(ctx, u0.Get("users_status"), "users_status");
        }

        if (input.Agents.Count > 0)
        {
            var a0 = input.Agents[0];
            foreach (var kv in a0.Fields)
            {
                ctx.Scalars[kv.Key] = kv.Value;
            }
        }

        if (input.Connectors.Count > 0)
        {
            var cn0 = input.Connectors[0];
            SetScalar(ctx, cn0.Get("Document_ConnectorName"), "Document_ConnectorName");
            SetScalar(ctx, cn0.Get("Document_Schedule"), "Document_Schedule");
            SetScalar(ctx, cn0.Get("Document_LastRan"), "Document_LastRan");
            SetScalar(ctx, cn0.Get("Document_SLMTest"), "Document_SLMTest");
            SetScalar(ctx, cn0.Get("Document_AggregationTest"), "Document_AggregationTest");
            SetScalar(ctx, cn0.Get("Document_ConnectorComment"), "Document_ConnectorComment");
        }

        // 5. Recommendations buckets
        ctx.Recommendations.AddRange(input.Recommendations);
        var highCount = input.Recommendations.Count(r => DocumentDataResolver.NormalizeSeverity(r.Severity) == "High");
        var medCount = input.Recommendations.Count(r => DocumentDataResolver.NormalizeSeverity(r.Severity) == "Medium");
        var lowCount = input.Recommendations.Count(r => DocumentDataResolver.NormalizeSeverity(r.Severity) == "Low");
        SetScalar(ctx, $"{highCount} priority item(s)", "HighPriorityImprovements", "HighPriority");
        SetScalar(ctx, $"{medCount} opportunity item(s)", "MediumPriorityImprovements", "MediumPriority");
        SetScalar(ctx, $"{lowCount} best-practice item(s)", "LowPriorityImprovements", "LowPriority");

        var recRows = input.Recommendations.Select(r =>
        {
            var row = new DocumentRowContext();
            row.Fields["severity"] = DocumentDataResolver.NormalizeSeverity(r.Severity);
            row.Fields["title"] = r.Title;
            row.Fields["comment"] = r.Comment;
            row.Fields["rag"] = DocumentDataResolver.NormalizeSeverity(r.Severity) switch
            {
                "High" => "Red",
                "Medium" => "Amber",
                _ => "Green"
            };
            return row;
        }).ToList();

        // 6. Extra scalars & alias expansion (including Atlas/SLM spelling pairs + modern dot paths)
        foreach (var kv in input.ExtraScalars)
        {
            ctx.Scalars[kv.Key] = kv.Value;
            ApplyKnownAliasMirrors(ctx, kv.Key, kv.Value);
        }

        // Custom fields
        foreach (var kv in input.CustomFields)
        {
            ctx.CustomFields[kv.Key] = kv.Value;
            ctx.Scalars[$"custom.{kv.Key}"] = kv.Value;
            if (!ctx.Scalars.ContainsKey(kv.Key) || string.IsNullOrEmpty(ctx.Scalars[kv.Key]))
            {
                ctx.Scalars[kv.Key] = kv.Value;
            }
        }

        // Answers: list answers print joined with ", ". The renderer HTML-encodes them like any scalar.
        foreach (var kv in input.Answers)
        {
            ctx.Answers[kv.Key] = kv.Value;
            ctx.Scalars[$"answers.{kv.Key}"] = string.Join(", ", kv.Value);
        }

        // 7. ORBIT scalars
        if (input.OrbitPlatformChecks.Count > 0)
        {
            var latest = input.OrbitPlatformChecks[0];
            SetScalar(ctx, latest.Get("status"), "orbit.latestCheck.status");
            SetScalar(ctx, latest.Get("sourcePlatform"), "orbit.latestCheck.sourcePlatform");
            SetScalar(ctx, latest.Get("checkedAt"), "orbit.latestCheck.checkedAt");
            SetScalar(ctx, latest.Get("staleDeviceCount"), "orbit.latestCheck.staleDeviceCount");
            SetScalar(ctx, latest.Get("quarantineCount"), "orbit.latestCheck.quarantineCount");
            SetScalar(ctx, latest.Get("rag"), "orbit.latestCheck.rag");
        }

        if (input.OrbitMetrics.Count > 0)
        {
            var latestMet = input.OrbitMetrics[0];
            SetScalar(ctx, latestMet.Get("totalDeviceCount"), "orbit.metrics.totalDeviceCount");
            SetScalar(ctx, latestMet.Get("activeDeviceCount"), "orbit.metrics.activeDeviceCount");
            SetScalar(ctx, latestMet.Get("staleDeviceCount"), "orbit.metrics.staleDeviceCount");
            SetScalar(ctx, latestMet.Get("metricDate"), "orbit.metrics.metricDate");
        }

        SetScalar(ctx, Score(input.Orbit?.TechnicalHealth?.Score), "orbit.metrics.techHealthScore");
        SetScalar(ctx, Score(input.Orbit?.Engagement?.Score), "orbit.metrics.engagementScore");

        var openSignals = input.OrbitSignals.Count(s => !string.Equals(s.Get("status"), "Resolved", StringComparison.OrdinalIgnoreCase));
        SetScalar(ctx, openSignals.ToString(CultureInfo.InvariantCulture), "orbit.openSignalsCount");

        // 8. Collections + legacy aliases
        RegisterCollection(ctx, input.Products, "products", "Rows_CustomerOverview_Products", "ProductsServices");
        RegisterCollection(ctx, input.Tasks, "tasks", "Rows_ProjectChecklist_Tasks", "ProjectTasks", "ProjectChecklist");
        RegisterCollection(ctx, recRows, "recommendations", "RecommendationRows");
        RegisterCollection(ctx, input.Servers, "servers", "Rows_Server_Healthcheck", "Rows_Server_Buildtable", "BuildServerSpec", "HealthCheckServerSpec");
        RegisterCollection(ctx, input.Currencies, "currencies", "Rows_Currency_Buildtable", "Rows_Currency_Healthcheck");
        RegisterCollection(ctx, input.Users, "users", "users_rows");
        RegisterCollection(ctx, input.Agents, "agents", "agent_rows");
        RegisterCollection(ctx, input.Connectors, "connectors", "connector_rows");
        RegisterCollection(ctx, input.OrbitPlatformChecks, "orbitPlatformChecks");
        RegisterCollection(ctx, input.OrbitSignals, "orbitSignals");
        RegisterCollection(ctx, input.OrbitMetrics, "orbitMetrics");

        // 9. Flags + module aliases
        foreach (var kv in input.Flags)
        {
            ctx.Flags[kv.Key] = kv.Value;
        }
        EnsureDefaultFlagAliases(ctx, input.PlatformType);

        // 10. Assets (embedded fallback Logo.png & Background2.png if not already in DB)
        foreach (var asset in input.Assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.AssetKey))
            {
                ctx.Assets[asset.AssetKey] = asset;
            }
            if (asset.Id != Guid.Empty)
            {
                ctx.Assets[asset.Id.ToString()] = asset;
            }
        }
        EnsureEmbeddedFallbackAssets(ctx);

        return ctx;
    }

    private static string Score(int? score) => score?.ToString(CultureInfo.InvariantCulture) ?? "Not scored";

    private static void SetScalar(DocumentRenderContext ctx, string value, params string[] keys)
    {
        foreach (var key in keys)
        {
            ctx.Scalars[key] = value;
        }
    }

    private static void RegisterCollection(
        DocumentRenderContext ctx,
        IReadOnlyList<DocumentRowContext> rows,
        params string[] keys)
    {
        foreach (var key in keys)
        {
            ctx.Collections[key] = rows;
        }
    }

    private static void ApplyKnownAliasMirrors(DocumentRenderContext ctx, string key, string value)
    {
        // Known legacy naming/spelling pairs from POWERAPPS_REFERENCE.md §6.4
        if (key.Equals("SLM_PortalAuthentication", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["SLMPortalAuthentication"] = value;
        }
        else if (key.Equals("SLMPortalAuthentication", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["SLM_PortalAuthentication"] = value;
        }
        else if (key.Equals("Atlas_DataVisibilityBasedOnOrgStructure", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_DataVisibilityBasedOnOrganizationStructure"] = value;
        }
        else if (key.Equals("Atlas_DataVisibilityBasedOnOrganizationStructure", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_DataVisibilityBasedOnOrgStructure"] = value;
        }
        else if (key.Equals("Atlas_ExternalLicenseIDUnique", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_CheckIfExternalLicenseIDUnique"] = value;
        }
        else if (key.Equals("Atlas_CheckIfExternalLicenseIDUnique", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Scalars["Atlas_ExternalLicenseIDUnique"] = value;
        }
    }

    private static void EnsureDefaultFlagAliases(DocumentRenderContext ctx, string platformType)
    {
        var isAtlas = platformType.Contains("Atlas", StringComparison.OrdinalIgnoreCase);

        if (!ctx.Flags.ContainsKey("includeCustomerOverview"))
        {
            ctx.Flags["includeCustomerOverview"] = ctx.GetFlag("includePlatformOverview", true);
        }

        if (!ctx.Flags.ContainsKey("includePlatformOverview"))
        {
            ctx.Flags["includePlatformOverview"] = ctx.GetFlag("includeCustomerOverview", true);
        }

        if (!ctx.Flags.ContainsKey("includeSnowServers"))
        {
            ctx.Flags["includeSnowServers"] = ctx.GetFlag("includeServerSpecs", !isAtlas);
        }

        if (!ctx.Flags.ContainsKey("includeServerSpecs"))
        {
            ctx.Flags["includeServerSpecs"] = ctx.GetFlag("includeSnowServers", !isAtlas);
        }

        if (!ctx.Flags.ContainsKey("includeSnowAgents"))
        {
            ctx.Flags["includeSnowAgents"] = ctx.GetFlag("includeAgents", true);
        }

        if (!ctx.Flags.ContainsKey("includeSimConnectors"))
        {
            ctx.Flags["includeSimConnectors"] = ctx.GetFlag("includeConnectors", true);
        }

        if (!ctx.Flags.ContainsKey("includeHealthcheckAdvice"))
        {
            ctx.Flags["includeHealthcheckAdvice"] = ctx.GetFlag("includeRecommendations", true);
        }

        if (!ctx.Flags.ContainsKey("includeSmaccSettings"))
        {
            var anyLegacySlm = ctx.GetFlag("includeAdDiscovery") || ctx.GetFlag("includeQuarantine") ||
                               ctx.GetFlag("includeCompliance") || ctx.GetFlag("includeCloudMetering");
            ctx.Flags["includeSmaccSettings"] = !isAtlas && (anyLegacySlm || !ctx.Flags.ContainsKey("includeAtlasPlatformSettings"));
        }

        if (!ctx.Flags.ContainsKey("includeAtlasPlatformSettings"))
        {
            ctx.Flags["includeAtlasPlatformSettings"] = isAtlas;
        }

        if (!ctx.Flags.ContainsKey("includeCurrencyManagement"))
        {
            ctx.Flags["includeCurrencyManagement"] = true;
        }

        if (!ctx.Flags.ContainsKey("includeUsers"))
        {
            ctx.Flags["includeUsers"] = true;
        }

        if (!ctx.Flags.ContainsKey("includePlatformUtilisation"))
        {
            ctx.Flags["includePlatformUtilisation"] = ctx.GetFlag("includeCompliance", true);
        }

        if (!ctx.Flags.ContainsKey("includeAdditionalModules"))
        {
            ctx.Flags["includeAdditionalModules"] = ctx.GetFlag("includeCustomFields") || ctx.GetFlag("includeOracleSettings");
        }
    }

    private static void EnsureEmbeddedFallbackAssets(DocumentRenderContext ctx)
    {
        var asm = typeof(DocumentDataResolver).Assembly;
        TryLoadEmbeddedAsset(ctx, asm, "SamSyncOrbit.Documents.Assets.Logo.png", "softcat-logo", "Softcat Logo", "image/png");
        TryLoadEmbeddedAsset(ctx, asm, "SamSyncOrbit.Documents.Assets.Background2.png", "softcat-cover-bg", "Softcat Cover Background", "image/png");
    }

    private static void TryLoadEmbeddedAsset(
        DocumentRenderContext ctx,
        System.Reflection.Assembly asm,
        string resourceName,
        string assetKey,
        string displayName,
        string contentType)
    {
        if (ctx.Assets.ContainsKey(assetKey))
        {
            return;
        }

        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return;
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ctx.Assets[assetKey] = new DocumentAssetData
        {
            AssetKey = assetKey,
            Name = displayName,
            ContentType = contentType,
            Bytes = ms.ToArray()
        };
    }
}
