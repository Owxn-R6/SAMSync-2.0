using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Documents;

/// <summary>Loads everything a document needs from the database into a <see cref="DocumentModelInput"/>.</summary>
internal static class DocumentModelLoader
{
    /// <summary>
    /// Returns the sample document instead when there is neither a document nor an account
    /// and the request allows it.
    /// </summary>
    public static async Task<DocumentModelInput> LoadAsync(
        SamSyncDbContext db,
        DocumentResolveRequest request,
        CancellationToken ct,
        SamSyncDbContext? referenceDb = null)
    {
        // Issue #319: lookups, products and assets are shared reference data, read from live in demo mode.
        var shared = referenceDb ?? db;
        SamDocumentEntity? doc = null;
        if (request.DocumentId is Guid docId)
        {
            doc = await db.Documents.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == docId && d.ArchivedAt == null, ct);
        }

        var accountId = request.AccountId ?? doc?.AccountId;

        SharedAccount? account = null;
        SamAccountProfile? profile = null;
        string platformType = "Snow License Manager";
        if (accountId is Guid aid)
        {
            account = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == aid && a.ArchivedAt == null, ct);
            profile = await db.AccountProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.AccountId == aid && p.ArchivedAt == null, ct);
            if (profile?.PlatformLookupId is Guid pid)
            {
                platformType = await shared.LookupCatalog.AsNoTracking()
                    .Where(l => l.Id == pid)
                    .Select(l => l.DisplayName)
                    .FirstOrDefaultAsync(ct) ?? platformType;
            }
        }

        SharedUser? consultant = null;
        if (doc?.ConsultantUserId is Guid cid)
        {
            consultant = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == cid && u.ArchivedAt == null, ct);
        }

        SamConsultancyProject? project = null;
        if (doc?.ProjectId is Guid projId)
        {
            project = await db.ConsultancyProjects.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == projId && p.ArchivedAt == null, ct);
        }
        else if (accountId is Guid aidProj)
        {
            project = await db.ConsultancyProjects.AsNoTracking()
                .Where(p => p.AccountId == aidProj && p.ArchivedAt == null)
                .OrderByDescending(p => p.UpdatedAt)
                .FirstOrDefaultAsync(ct);
        }

        var tasksQuery = db.ConsultancyTasks.AsNoTracking().Where(t => t.ArchivedAt == null);
        List<SamConsultancyTask> tasks = [];
        if (doc is not null)
        {
            tasks = await tasksQuery
                .Where(t => t.DocumentId == doc.Id || (doc.ProjectId != null && t.ProjectId == doc.ProjectId))
                .OrderBy(t => t.CreatedAt)
                .ToListAsync(ct);
        }
        else if (project is not null)
        {
            tasks = await tasksQuery
                .Where(t => t.ProjectId == project.Id)
                .OrderBy(t => t.CreatedAt)
                .ToListAsync(ct);
        }

        var recommendations = doc is not null
            ? await db.DocumentRecommendations.AsNoTracking()
                .Where(r => r.DocumentId == doc.Id && r.ArchivedAt == null)
                .OrderBy(r => r.SortOrder)
                .ToListAsync(ct)
            : [];

        List<SamMasterServer> servers = [];
        if (accountId is Guid aidSrv)
        {
            var linkedServerIds = await db.ServerAccounts.AsNoTracking()
                .Where(sa => sa.AccountId == aidSrv)
                .Select(sa => sa.ServerId)
                .ToListAsync(ct);

            var speEnvs = await db.AccountPlatforms.AsNoTracking()
                .Where(x => x.AccountId == aidSrv && !x.IsMain && x.Platform == "SPE" && x.Location != null)
                .Select(x => x.Location!)
                .ToListAsync(ct);
            var serverAccountProfile = await db.AccountProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.AccountId == aidSrv, ct);
            if (serverAccountProfile?.PlatformLookupId is Guid platId && serverAccountProfile.PlatformLocationLookupId is Guid locId)
            {
                var lookupValues = await db.LookupCatalog.AsNoTracking()
                    .Where(l => l.Id == platId || l.Id == locId)
                    .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
                if (lookupValues.TryGetValue(platId, out var plat)
                    && string.Equals(plat, "SPE", StringComparison.OrdinalIgnoreCase)
                    && lookupValues.TryGetValue(locId, out var loc)
                    && loc is "2" or "3" or "4" or "5")
                {
                    speEnvs.Add(loc);
                }
            }

            servers = await db.MasterServers.AsNoTracking()
                .Where(s => s.ArchivedAt == null && (
                    s.AccountId == aidSrv
                    || linkedServerIds.Contains(s.Id)
                    || (s.HostingType == "SPE" && speEnvs.Contains(s.SpeEnvironment!))
                    || (doc != null && s.LatestDocumentId == doc.Id)))
                .OrderBy(s => s.ServerName)
                .ToListAsync(ct);
        }
        else if (doc is not null)
        {
            servers = await db.MasterServers.AsNoTracking()
                .Where(s => s.ArchivedAt == null && s.LatestDocumentId == doc.Id)
                .OrderBy(s => s.ServerName)
                .ToListAsync(ct);
        }

        var contacts = accountId is Guid aidContacts
            ? await db.Contacts.AsNoTracking()
                .Where(c => c.AccountId == aidContacts && c.ArchivedAt == null)
                .OrderBy(c => c.FullName)
                .ToListAsync(ct)
            : [];

        var accountProducts = accountId is Guid aidProd
            ? await db.AccountProducts.AsNoTracking()
                .Where(ap => ap.AccountId == aidProd && ap.ArchivedAt == null)
                .ToListAsync(ct)
            : [];
        var productIds = accountProducts.Select(ap => ap.ProductId).Distinct().ToList();
        var productsById = productIds.Count > 0
            ? await shared.Products.AsNoTracking()
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct)
            : new Dictionary<Guid, SharedProduct>();

        var openCasesCount = accountId is Guid aidCases
            ? await db.Cases.AsNoTracking()
                .CountAsync(c => c.AccountId == aidCases && c.ArchivedAt == null && c.OpenedAt >= DateTimeOffset.UtcNow.AddMonths(-12), ct)
            : 0;

        var connectorRecords = accountId is Guid aidConn
            ? await db.ConnectorRecords.AsNoTracking()
                .Where(cr => cr.AccountId == aidConn && cr.ArchivedAt == null)
                .OrderByDescending(cr => cr.SyncedAt)
                .Take(100)
                .ToListAsync(ct)
            : [];

        // ORBIT telemetry (correlated in-memory via AccountId; zero cross-schema FKs)
        await using var orbitDb = OrbitDbContext.On(db);
        var platformChecks = accountId is Guid aidChecks
            ? await orbitDb.PlatformChecks.AsNoTracking()
                .Where(c => c.AccountId == aidChecks)
                .OrderByDescending(c => c.CheckedAt)
                .Take(10)
                .ToListAsync(ct)
            : [];

        var orbitSignals = accountId is Guid aidSig
            ? await orbitDb.Signals.AsNoTracking()
                .Where(s => s.AccountId == aidSig)
                .OrderByDescending(s => s.DetectedAt)
                .Take(25)
                .ToListAsync(ct)
            : [];

        var orbitMetrics = accountId is Guid aidMet
            ? await orbitDb.AccountMetricsDaily.AsNoTracking()
                .Where(m => m.AccountId == aidMet)
                .OrderByDescending(m => m.MetricDate)
                .Take(30)
                .ToListAsync(ct)
            : [];

        // Load all active raster document assets for inline rendering
        var dbAssets = await shared.DocumentAssets.AsNoTracking()
            .Where(a => a.ArchivedAt == null)
            .ToListAsync(ct);

        if (doc is null && account is null && request.UseSampleDataIfMissing)
        {
            var sample = DocumentSampleData.Create(request.SourceApp);
            foreach (var asset in dbAssets)
            {
                sample.Assets.Add(DocumentEntityRows.MapAsset(asset));
            }
            return sample;
        }

        // The InMemory database has no ORBIT view to read.
        var orbit = account is not null && db.Database.IsRelational()
            ? await OrbitIndicatorReader.ReadAsync(db.Database.GetDbConnection(), account.Id, ct)
            : null;

        var input = new DocumentModelInput
        {
            Orbit = orbit,
            DocumentId = doc?.Id ?? request.DocumentId,
            AccountId = accountId,
            DocumentTitle = doc?.DocumentName ?? (account is not null ? $"{account.Name} — {(request.SourceApp == "orbit" ? "ORBIT QBR Pack" : "Technical Report")}" : "Untitled Document"),
            DocumentDate = (doc?.DocumentDate ?? LondonClock.Today()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DocumentStatus = doc?.Status ?? "Draft",
            DocumentFormat = doc?.DocumentFormat ?? (request.SourceApp == "orbit" ? "ORBIT QBR Pack" : "Classic Snow Healthcheck"),
            Sensitivity = "External",
            CustomerName = account?.Name ?? "Customer",
            PlatformType = platformType,
            AccountManager = account?.AccountManager ?? string.Empty,
            DeviceCount = profile?.DeviceCount ?? 0,
            RenewalDate = profile?.NextRenewalDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            ConsultantName = consultant?.FullName ?? "SAM Consultant",
            ConsultantDate = (doc?.DocumentDate ?? LondonClock.Today()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ConsultantSignature = consultant?.SignatureBlobUri ?? consultant?.FullName ?? string.Empty,
            ProjectOrderRef = project?.OrderRef ?? string.Empty,
            InHoursDays = doc?.InHoursDays ?? 0,
            OutOfHoursDays = doc?.OutOfHoursDays ?? 0,
            PortalUrl = doc?.PortalUrl ?? string.Empty,
            PortalAuthMethod = doc?.PortalAuthMethod ?? "SSO",
            InventoriedDevices = doc?.InventoriedDevices ?? 0,
            CompliantApplications = doc?.CompliantApplications ?? 0,
            OverlicensedApplications = doc?.OverlicensedApplications ?? 0,
            UnderlicensedApplications = doc?.UnderlicensedApplications ?? 0,
            SupportCases12m = (doc?.SupportCases12m ?? 0) > 0 ? doc!.SupportCases12m : openCasesCount
        };

        // Parse JSON columns on SamDocumentEntity
        if (doc is not null)
        {
            DocumentJsonColumns.MergeFlagsFromJson(doc.SectionFlagsJson, input.Flags);
            DocumentJsonColumns.MergeDictionaryFromJson(doc.SignoffJson, input.ExtraScalars);
            DocumentJsonColumns.MergeDictionaryFromJson(doc.AssessmentMetricsJson, input.ExtraScalars);
            DocumentJsonColumns.MergeDictionaryFromJson(doc.CustomFieldsJson, input.CustomFields);
            DocumentJsonColumns.MergeCurrenciesFromJson(doc.CurrenciesJson, input.Currencies);
            DocumentJsonColumns.MergeAgentsFromJson(doc.AgentsJson, input.Agents, input.ExtraScalars);
        }

        // Products & Connectors
        var includedProductIds = DocumentJsonColumns.ParseGuidSet(doc?.IncludedProductIdsJson);
        foreach (var ap in accountProducts)
        {
            if (includedProductIds.Count > 0 && !includedProductIds.Contains(ap.ProductId))
            {
                continue;
            }

            productsById.TryGetValue(ap.ProductId, out var prod);
            var prodName = prod?.ProductName ?? "Snow Product";
            if (prod?.IsConnector == true)
            {
                input.Connectors.Add(DocumentEntityRows.Connector(ap, prodName));
            }
            else
            {
                input.Products.Add(DocumentEntityRows.Product(ap, prodName));
            }
        }

        // Enrich connectors from shared.connector_records if none found via accountProducts
        if (input.Connectors.Count == 0 && connectorRecords.Count > 0)
        {
            input.Connectors.AddRange(connectorRecords.Take(20).Select(DocumentEntityRows.ConnectorRecord));
        }

        input.Tasks.AddRange(tasks.Select(DocumentEntityRows.Task));
        input.Recommendations.AddRange(recommendations.Select(DocumentEntityRows.Recommendation));
        input.Servers.AddRange(servers.Select(DocumentEntityRows.Server));
        input.Users.AddRange(contacts.Select(DocumentEntityRows.User));
        input.OrbitPlatformChecks.AddRange(platformChecks.Select(DocumentEntityRows.PlatformCheck));
        input.OrbitSignals.AddRange(orbitSignals.Select(DocumentEntityRows.Signal));
        input.OrbitMetrics.AddRange(orbitMetrics.Select(DocumentEntityRows.Metric));

        foreach (var asset in dbAssets)
        {
            input.Assets.Add(DocumentEntityRows.MapAsset(asset));
        }

        // Map the document tabs (sign-off, customer overview, SMACC and Atlas settings) onto
        // the template tags. This runs last because the sign-off checklist replaces the
        // project's task list and the overview figures override the account's.
        if (doc is not null)
        {
            DocumentTabContentProjector.Apply(doc.SignoffJson, input);
            DocumentTabContentProjector.Apply(doc.AssessmentMetricsJson, input);
        }
        input.LicenseCompleteness = DocumentDataResolver.ComputeLicenseCompleteness(input.InventoriedDevices, input.LicensedDevices);

        return input;
    }
}
