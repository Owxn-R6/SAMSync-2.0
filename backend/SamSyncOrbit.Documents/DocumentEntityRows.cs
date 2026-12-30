using System.Globalization;
using System.Text.Json;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Documents;

/// <summary>Maps database rows onto template rows, with every legacy and modern column name.</summary>
internal static class DocumentEntityRows
{
    public static DocumentRowContext Connector(SharedAccountProduct ap, string prodName)
    {
        var connRow = new DocumentRowContext();
        connRow.Fields["Document_ConnectorName"] = prodName;
        connRow.Fields["name"] = prodName;
        connRow.Fields["Document_Schedule"] = ap.Schedule ?? "Scheduled";
        connRow.Fields["schedule"] = ap.Schedule ?? "Scheduled";
        connRow.Fields["Document_LastRan"] = ap.UpdatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        connRow.Fields["lastRan"] = ap.UpdatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        connRow.Fields["Document_SLMTest"] = ap.PassedPortalTest ? "Green" : "Amber";
        connRow.Fields["slmTest"] = ap.PassedPortalTest ? "Green" : "Amber";
        connRow.Fields["Document_AggregationTest"] = ap.PassedAggregationTest ? "Green" : "Red";
        connRow.Fields["aggregationTest"] = ap.PassedAggregationTest ? "Green" : "Red";
        connRow.Fields["Document_ConnectorComment"] = ap.TestingNote ?? string.Empty;
        connRow.Fields["comment"] = ap.TestingNote ?? string.Empty;
        return connRow;
    }

    public static DocumentRowContext Product(SharedAccountProduct ap, string prodName)
    {
        var state = ap.PassedAggregationTest && ap.PassedPortalTest
            ? "Active / Healthy"
            : ap.PassedPortalTest || ap.PassedAggregationTest
                ? "Partial"
                : "Pending Verification";
        var prodRow = new DocumentRowContext();
        prodRow.Fields["ProductName"] = prodName;
        prodRow.Fields["Product"] = prodName;
        prodRow.Fields["Product_State"] = state;
        prodRow.Fields["ProductState"] = state;
        prodRow.Fields["OrderRef"] = ap.OrderRef ?? string.Empty;
        prodRow.Fields["QuickStats"] = string.IsNullOrWhiteSpace(ap.OrderRef) ? state : $"{state} ({ap.OrderRef})";
        return prodRow;
    }

    public static DocumentRowContext ConnectorRecord(SharedConnectorRecord cr)
    {
        var connRow = new DocumentRowContext();
        connRow.Fields["Document_ConnectorName"] = $"{cr.PlatformType}: {cr.DatasetKey}";
        connRow.Fields["name"] = $"{cr.PlatformType}: {cr.DatasetKey}";
        connRow.Fields["Document_Schedule"] = "Automated Sync";
        connRow.Fields["schedule"] = "Automated Sync";
        connRow.Fields["Document_LastRan"] = cr.SyncedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        connRow.Fields["lastRan"] = cr.SyncedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        connRow.Fields["Document_SLMTest"] = "Green";
        connRow.Fields["slmTest"] = "Green";
        connRow.Fields["Document_AggregationTest"] = "Green";
        connRow.Fields["aggregationTest"] = "Green";
        connRow.Fields["Document_ConnectorComment"] = cr.ExternalId;
        connRow.Fields["comment"] = cr.ExternalId;
        return connRow;
    }

    public static DocumentRowContext Task(SamConsultancyTask t)
    {
        var row = new DocumentRowContext();
        row.Fields["Document_Task"] = t.TaskName;
        row.Fields["task"] = t.TaskName;
        // Issue #781: the customer sees a SOW's total only, so a task the SOW made prints no hours of its own
        row.Fields["Document_TaskVersion"] = t.SowKey.Length == 0 && t.EstimatedHours > 0 ? $"{t.EstimatedHours:0.##}h" : "Standard";
        row.Fields["version"] = row.Fields["Document_TaskVersion"];
        row.Fields["completed"] = t.StatusCode;
        row.Fields["status"] = t.StatusCode;
        return row;
    }

    public static RecommendationItem Recommendation(SamDocumentRecommendation r)
    {
        return new RecommendationItem
        {
            Severity = DocumentDataResolver.NormalizeSeverity(r.Severity),
            Title = r.Title,
            Comment = r.Comment,
            SortOrder = r.SortOrder
        };
    }

    public static DocumentRowContext Server(SamMasterServer s)
    {
        var sRow = new DocumentRowContext();
        sRow.Fields["Document_ServerName"] = s.ServerName;
        sRow.Fields["serverName"] = s.ServerName;
        sRow.Fields["ServerUse"] = s.ServerPurpose;
        sRow.Fields["Document_ServerPurpose"] = s.ServerPurpose;
        sRow.Fields["ServerAppVersion"] = s.AppVersion ?? "N/A";
        sRow.Fields["Document_ApplicationVersion"] = s.AppVersion ?? "N/A";
        sRow.Fields["Document_ServerApplicationVersion"] = s.AppVersion ?? "N/A";
        sRow.Fields["ServerOS"] = s.OperatingSystem ?? string.Empty;
        sRow.Fields["Document_OperatingSystem"] = s.OperatingSystem ?? string.Empty;
        sRow.Fields["ServerCPU"] = s.CpuSpec ?? string.Empty;
        sRow.Fields["Document_vCPU"] = s.CpuSpec ?? string.Empty;
        sRow.Fields["ServerRAM"] = s.RamGb > 0 ? $"{s.RamGb} GB" : string.Empty;
        sRow.Fields["Document_RAM"] = sRow.Fields["ServerRAM"];
        sRow.Fields["ServerStorage"] = s.DiskStorageSummary ?? string.Empty;
        sRow.Fields["Document_DriveStorage"] = s.DiskStorageSummary ?? string.Empty;
        sRow.Fields["Document_ServerSpecifications"] = $"{s.OperatingSystem ?? "OS N/A"} | {s.CpuSpec ?? "CPU N/A"} | {s.RamGb} GB RAM | {s.DiskStorageSummary ?? "Storage N/A"}";
        sRow.Fields["Document_ServerSpecificationRAG"] = s.HwSpecRag;
        sRow.Fields["hwSpecRag"] = s.HwSpecRag;
        sRow.Fields["Document_ServerSpecificationsComment"] = s.HwSpecComment ?? string.Empty;
        sRow.Fields["Document_ServerVersionComment"] = s.AppVersionComment ?? string.Empty;
        sRow.Fields["appVersionRag"] = s.AppVersionRag;
        sRow.Fields["overallRag"] = s.OverallRag;

        var nested = BuildPurposeVersions(s);
        sRow.NestedCollections["purposeVersions"] = nested;
        sRow.NestedCollections["Rows_ServerPurposeVersions"] = nested;
        sRow.NestedCollections["Rows_Server_PurposeVersion_Build"] = nested;
        return sRow;
    }

    public static DocumentRowContext User(SharedContact c)
    {
        var uRow = new DocumentRowContext();
        var username = !string.IsNullOrWhiteSpace(c.SnowPortalUsername) ? c.SnowPortalUsername : c.Email ?? c.FullName;
        uRow.Fields["users_username"] = username;
        uRow.Fields["username"] = username;
        uRow.Fields["fullName"] = c.FullName;
        uRow.Fields["users_role"] = c.AccountPermission ?? c.JobRole ?? "Standard";
        uRow.Fields["role"] = uRow.Fields["users_role"];
        var status = c.ApplicationLastActiveAt is not null ? "Active" : "Invited";
        uRow.Fields["users_status"] = status;
        uRow.Fields["status"] = status;
        uRow.Fields["rag"] = c.ApplicationLastActiveAt is not null ? "Green" : "Amber";
        return uRow;
    }

    public static DocumentRowContext PlatformCheck(OrbitPlatformCheck chk)
    {
        var cRow = new DocumentRowContext();
        cRow.Fields["sourcePlatform"] = chk.SourcePlatform;
        cRow.Fields["status"] = chk.Status;
        cRow.Fields["rag"] = DocumentDataResolver.MapStatusToRag(chk.Status);
        cRow.Fields["checkedAt"] = chk.CheckedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        cRow.Fields["staleDeviceCount"] = chk.StaleDeviceCount.ToString(CultureInfo.InvariantCulture);
        cRow.Fields["quarantineCount"] = chk.QuarantineCount.ToString(CultureInfo.InvariantCulture);
        return cRow;
    }

    public static DocumentRowContext Signal(OrbitSignal sig)
    {
        var sigRow = new DocumentRowContext();
        sigRow.Fields["signalKey"] = sig.SignalKey;
        sigRow.Fields["title"] = sig.Title;
        sigRow.Fields["severity"] = sig.Severity;
        sigRow.Fields["rag"] = sig.Severity;
        sigRow.Fields["status"] = sig.Status;
        sigRow.Fields["recommendedAction"] = sig.RecommendedAction ?? string.Empty;
        sigRow.Fields["detectedAt"] = sig.DetectedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return sigRow;
    }

    public static DocumentRowContext Metric(OrbitAccountMetricDaily met)
    {
        var mRow = new DocumentRowContext();
        mRow.Fields["metricDate"] = met.MetricDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        mRow.Fields["sourcePlatform"] = met.SourcePlatform;
        mRow.Fields["totalDeviceCount"] = met.TotalDeviceCount.ToString(CultureInfo.InvariantCulture);
        mRow.Fields["activeDeviceCount"] = met.ActiveDeviceCount.ToString(CultureInfo.InvariantCulture);
        mRow.Fields["staleDeviceCount"] = met.StaleDeviceCount.ToString(CultureInfo.InvariantCulture);
        // ORBIT keeps no daily history here; the keys stay so saved templates still resolve.
        mRow.Fields["techHealthScore"] = "N/A";
        mRow.Fields["engagementScore"] = "N/A";
        return mRow;
    }

    public static DocumentAssetData MapAsset(DocumentAsset entity) => new()
    {
        Id = entity.Id,
        AssetKey = entity.AssetKey,
        Name = entity.Name,
        ContentType = entity.ContentType,
        Bytes = entity.ContentBytes
    };

    public static List<DocumentRowContext> BuildPurposeVersions(SamMasterServer s)
    {
        var list = new List<DocumentRowContext>();

        // Always emit primary server purpose + version row
        var primary = new DocumentRowContext();
        primary.Fields["Document_ServerPurpose"] = s.ServerPurpose;
        primary.Fields["purpose"] = s.ServerPurpose;
        primary.Fields["Document_ServerApplicationVersion"] = s.AppVersion ?? "N/A";
        primary.Fields["version"] = s.AppVersion ?? "N/A";
        primary.Fields["rag"] = s.AppVersionRag;
        primary.Fields["Document_ServerVersionComment"] = s.AppVersionComment ?? string.Empty;
        primary.Fields["comment"] = s.AppVersionComment ?? string.Empty;
        list.Add(primary);

        // Parse optional additional purpose/version items from ServicesJson if formatted with version/purpose metadata
        if (!string.IsNullOrWhiteSpace(s.ServicesJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(s.ServicesJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        if (el.ValueKind != JsonValueKind.Object) continue;
                        var purpose = DocumentJsonColumns.GetJsonString(el, "purpose") ?? DocumentJsonColumns.GetJsonString(el, "serviceName");
                        var version = DocumentJsonColumns.GetJsonString(el, "version") ?? DocumentJsonColumns.GetJsonString(el, "appVersion") ?? DocumentJsonColumns.GetJsonString(el, "status");
                        if (string.IsNullOrWhiteSpace(purpose) || string.Equals(purpose, s.ServerPurpose, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var sub = new DocumentRowContext();
                        sub.Fields["Document_ServerPurpose"] = purpose;
                        sub.Fields["purpose"] = purpose;
                        sub.Fields["Document_ServerApplicationVersion"] = version ?? "N/A";
                        sub.Fields["version"] = version ?? "N/A";
                        sub.Fields["rag"] = DocumentJsonColumns.GetJsonString(el, "rag") ?? DocumentDataResolver.MapStatusToRag(version);
                        sub.Fields["Document_ServerVersionComment"] = DocumentJsonColumns.GetJsonString(el, "comment") ?? string.Empty;
                        sub.Fields["comment"] = sub.Fields["Document_ServerVersionComment"];
                        list.Add(sub);
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed optional ServicesJson
            }
        }

        return list;
    }
}
