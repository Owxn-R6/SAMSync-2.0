using System.Globalization;
using System.Text.Json;

namespace SamSyncOrbit.Documents;

/// <summary>
/// Maps the SAMSync document tabs onto the PowerApps template tags.
///
/// The SAMSync frontend saves its tabs under its own names (for example
/// <c>smaccSettings.adDeviceDiscovery</c>, <c>agents[].agentName</c>,
/// <c>overviewLicensedDevices</c>, <c>detailsOfWork</c>), and the API stores them as they are
/// in signoff_json, assessment_metrics_json and agents_json. The templates use the tag names
/// from the original PowerApps flow (<c>SLM_AD_DeviceDiscovery</c>, <c>Agent_ConfigName</c>,
/// <c>Licensed_Devices</c>, <c>Document_ProjectComments</c>; see Library/FieldMap.json in the
/// PowerAppsDocumentDesign repo). Without this mapping those tags render empty.
///
/// KEEP IN STEP with the tab types in frontend/src/types.ts (SamDocument, SmaccSettings,
/// AtlasSettings, DocumentAgent, DocumentProjectTask) and the keys in
/// backend/SamSync.Api/Data/DocumentContentMapper.cs.
/// </summary>
public static class DocumentTabContentProjector
{
    /// <summary>
    /// Applies whichever tab keys the JSON object holds. It can be called once per stored
    /// column (signoff_json, assessment_metrics_json) or once with all tab fields together.
    /// Malformed JSON is ignored.
    /// </summary>
    public static void Apply(string? json, DocumentModelInput input)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                Apply(doc.RootElement, input);
            }
        }
        catch (JsonException)
        {
            // A malformed column is treated as empty.
        }
    }

    public static void Apply(JsonElement content, DocumentModelInput input)
    {
        if (content.ValueKind != JsonValueKind.Object) return;

        ApplySignoff(content, input);
        ApplyOverview(content, input);

        if (TryGetObject(content, "smaccSettings", out var smacc))
        {
            ApplySmacc(smacc, input);
        }

        if (TryGetObject(content, "atlasSettings", out var atlas))
        {
            ApplyAtlas(atlas, input);
        }
    }

    /// <summary>
    /// Adds the template's column names to an agent row saved by the frontend. Rows that
    /// already use the template names (older data, PowerApps imports) keep their values.
    /// </summary>
    public static void AddAgentAliases(DocumentRowContext row)
    {
        CopyIfMissing(row, "agentName", "Document_AgentName", "Agent_ConfigName");
        CopyIfMissing(row, "operatingSystem", "Agent_OS_Name");
        CopyIfMissing(row, "endpointAddress", "Agent_EndpointAddress");
        CopyIfMissing(row, "agentVersion", "Document_SupportedAgentValue", "Document_AgentVersion");
        CopyIfMissing(row, "loggingLevel", "Agent_LoggingLevel");

        if (row.Fields.TryGetValue("cloudAppMetering", out var metering) && !HasValue(row, "Agent_SaaSMetering"))
        {
            row.Fields["Agent_SaaSMetering"] = metering.ToLowerInvariant() switch
            {
                "true" => "Enabled",
                "false" => "Disabled",
                _ => metering
            };
        }
    }

    private static void ApplySignoff(JsonElement c, DocumentModelInput input)
    {
        // FieldMap.json: Document_ProjectComments <- oh_detailsofwork
        if (TryGetText(c, "detailsOfWork", out var details) && details.Length > 0)
        {
            input.ProjectComments = details;
        }

        // The order reference on the document wins over the project's.
        if (TryGetText(c, "orderReference", out var orderRef) && orderRef.Length > 0)
        {
            input.ProjectOrderRef = orderRef;
        }

        SetExtra(input, c, "purchaseOrderNumber", "Document_PurchaseOrderNumber", "document.purchaseOrderNumber");
        SetExtra(input, c, "scopeOfWorkName", "Document_ScopeOfWork", "document.scopeOfWork");
        SetExtra(input, c, "generatedFileName", "document.generatedFileName");

        // The checklist on the sign-off tab is what the consultant filled in for this
        // document, so it replaces the project's task list when it has rows.
        if (c.TryGetProperty("projectTasks", out var tasks) && tasks.ValueKind == JsonValueKind.Array)
        {
            var rows = new List<DocumentRowContext>();
            foreach (var t in tasks.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.Object) continue;
                TryGetText(t, "taskName", out var name);
                if (name.Length == 0) continue;
                TryGetText(t, "version", out var version);
                TryGetText(t, "taskStatus", out var status);

                var row = new DocumentRowContext();
                row.Fields["Document_Task"] = name;
                row.Fields["task"] = name;
                row.Fields["Document_TaskVersion"] = version;
                row.Fields["version"] = version;
                row.Fields["status"] = status;
                row.Fields["completed"] = status;
                rows.Add(row);
            }

            if (rows.Count > 0)
            {
                input.Tasks.Clear();
                input.Tasks.AddRange(rows);
            }
        }
    }

    private static void ApplyOverview(JsonElement c, DocumentModelInput input)
    {
        if (TryGetInt(c, "overviewInventoriedDevices", out var inventoried) && inventoried > 0)
        {
            input.InventoriedDevices = inventoried;
        }

        // FieldMap.json: Licensed_Devices <- oh_overviewlicenseddevices
        if (TryGetInt(c, "overviewLicensedDevices", out var licensed) && licensed > 0)
        {
            input.LicensedDevices = licensed;
        }

        if (TryGetText(c, "overviewRenewalDate", out var renewal) && renewal.Length > 0)
        {
            input.RenewalDate = renewal;
        }

        if (TryGetInt(c, "overviewSupportCases12M", out var cases) && cases > 0)
        {
            input.SupportCases12m = cases;
        }
    }

    private static void ApplySmacc(JsonElement s, DocumentModelInput input)
    {
        if (TryGetText(s, "portalUrl", out var url) && url.Length > 0) input.PortalUrl = url;
        if (TryGetText(s, "portalAuthMethod", out var auth) && auth.Length > 0) input.PortalAuthMethod = auth;

        var hasDevice = TryGetBool(s, "adDeviceDiscovery", out var device);
        var hasUser = TryGetBool(s, "adUserDiscovery", out var user);
        if (hasDevice) Set(input, OnOff(device), "SLM_AD_DeviceDiscovery");
        if (hasUser) Set(input, OnOff(user), "SLM_AD_UserDiscovery");
        if (hasDevice || hasUser) Set(input, OnOff(device || user), "SLM_AD_Discovery");

        SetDays(input, s, "adDiscoveryPeriodDays", "SLM_AD_DiscoveryPeriod");
        SetBool(input, s, "cloudAppMetering", "SLM_CloudMetering");
        SetBool(input, s, "complianceCleanupActive", "SLM_ComplianceCleanup_Active");
        SetNumber(input, s, "complianceCleanupMonths", "SLM_ComplianceCleanup_Months");

        // SAMSync has one set of device quarantine settings; the PowerApps template shows
        // them under both "Quarantine" and "Device Quarantine".
        SetBool(input, s, "deviceQuarantineActive", "SLM_DeviceQuarantine_Active", "SLM_Quarantine_Active");
        SetNumber(input, s, "deviceQuarantineDays", "SLM_DeviceQuarantine_Days", "SLM_Quarantine_Days");
        SetBool(input, s, "deviceQuarantineDeleteActive", "SLM_Quarantine_DeleteActive");
        SetNumber(input, s, "deviceQuarantineDeleteDays", "SLM_Quarantine_DeleteDays", "SLM_DeviceQuarantine_ManagementActionDays");
        SetText(input, s, "quarantineAction", "SLM_Quarantine_DeleteAction", "SLM_DeviceQuarantine_ManagementAction");

        SetBool(input, s, "userQuarantineActive", "SLM_UserQuarantine_Active");
        SetNumber(input, s, "userQuarantineDays", "SLM_UserQuarantine_Days");
        SetBool(input, s, "userQuarantineDeleteActive", "SLM_UserQuarantine_DeleteActive");
        SetNumber(input, s, "userQuarantineDeleteDays", "SLM_UserQuarantine_DeleteDays");
    }

    private static void ApplyAtlas(JsonElement a, DocumentModelInput input)
    {
        // Atlas has its own authentication setting, separate from the SMACC portal's.
        SetText(input, a, "portalAuthMethod", "Atlas_PortalAuthentication", "atlas.portalAuthentication");
        SetText(input, a, "externalAccess", "Atlas_ExternalAccessEnabled");
        SetBool(input, a, "saveIncompleteLicenses", "Atlas_SaveIncompleteLicenses");
        SetBool(input, a, "licenseExternalIdUsed", "Atlas_ExternalLicenseIDUnique", "Atlas_CheckIfExternalLicenseIDUnique");
        SetText(input, a, "allowlistFileExtensions", "Atlas_AllowlistFileExtensions");
        SetText(input, a, "denylistFileExtensions", "Atlas_DenylistFileExtensions");
        SetBool(input, a, "enableAtlassianIntegration", "Atlas_EnableAtlassianIntegration");
        SetDays(input, a, "adDiscoveryPeriodDays", "Atlas_ADDiscoveryPeriod");
        SetNumber(input, a, "deviceQuarantineDays", "Atlas_DeviceQuarantineDays");
        SetText(input, a, "deviceQuarantineDeleteAction", "Atlas_DeviceQuarantineDeleteAction");
        SetBool(input, a, "deviceQuarantineDeleteActive", "Atlas_DeviceQuarantineDeleteActive");
        SetNumber(input, a, "daysBeforeRemovingInactiveDatacentres", "Atlas_DaysBeforeRemovingInactiveDatacenters");
        SetNumber(input, a, "userQuarantineDays", "Atlas_UserQuarantineDays");
        SetNumber(input, a, "userQuarantineDeleteDays", "Atlas_UserQuarantineDeleteDays");
        SetBool(input, a, "userQuarantineDeleteActive", "Atlas_UserQuarantineDeleteActive");

        if (TryGetNumberText(a, "historicSoftwareUsageMeteringMonths", out var months))
        {
            Set(input, $"{months} months", "Atlas_HistoricSoftwareUsageMetering");
        }
    }

    private static string OnOff(bool value) => value ? "Enabled" : "Disabled";

    private static void Set(DocumentModelInput input, string value, params string[] tags)
    {
        foreach (var tag in tags)
        {
            input.ExtraScalars[tag] = value;
        }
    }

    private static void SetExtra(DocumentModelInput input, JsonElement obj, string prop, params string[] tags)
    {
        if (TryGetText(obj, prop, out var text) && text.Length > 0) Set(input, text, tags);
    }

    private static void SetText(DocumentModelInput input, JsonElement obj, string prop, params string[] tags)
        => SetExtra(input, obj, prop, tags);

    private static void SetBool(DocumentModelInput input, JsonElement obj, string prop, params string[] tags)
    {
        if (TryGetBool(obj, prop, out var value)) Set(input, OnOff(value), tags);
    }

    private static void SetNumber(DocumentModelInput input, JsonElement obj, string prop, params string[] tags)
    {
        if (TryGetNumberText(obj, prop, out var text)) Set(input, text, tags);
    }

    private static void SetDays(DocumentModelInput input, JsonElement obj, string prop, params string[] tags)
    {
        if (TryGetNumberText(obj, prop, out var text)) Set(input, text == "1" ? "1 day" : $"{text} days", tags);
    }

    private static bool TryGetObject(JsonElement obj, string prop, out JsonElement value)
        => obj.TryGetProperty(prop, out value) && value.ValueKind == JsonValueKind.Object;

    private static bool TryGetText(JsonElement obj, string prop, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(prop, out var el)) return false;
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                value = el.GetString()?.Trim() ?? string.Empty;
                return true;
            case JsonValueKind.Number:
                value = el.GetRawText();
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetBool(JsonElement obj, string prop, out bool value)
    {
        value = false;
        if (!obj.TryGetProperty(prop, out var el)) return false;
        switch (el.ValueKind)
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                return true;
            case JsonValueKind.String when bool.TryParse(el.GetString(), out var parsed):
                value = parsed;
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetNumberText(JsonElement obj, string prop, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(prop, out var el)) return false;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var number))
        {
            value = number.ToString("0.##", CultureInfo.InvariantCulture);
            return true;
        }
        if (el.ValueKind == JsonValueKind.String &&
            decimal.TryParse(el.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed.ToString("0.##", CultureInfo.InvariantCulture);
            return true;
        }
        return false;
    }

    private static bool TryGetInt(JsonElement obj, string prop, out int value)
    {
        value = 0;
        if (!obj.TryGetProperty(prop, out var el)) return false;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var number))
        {
            value = (int)Math.Round(number);
            return true;
        }
        return el.ValueKind == JsonValueKind.String &&
               int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool HasValue(DocumentRowContext row, string key)
        => row.Fields.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v);

    private static void CopyIfMissing(DocumentRowContext row, string source, params string[] targets)
    {
        if (!row.Fields.TryGetValue(source, out var value)) return;
        foreach (var target in targets)
        {
            if (!HasValue(row, target)) row.Fields[target] = value;
        }
    }
}
