using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Catalog;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

public sealed record UpsertPipelineSummary(
    int InsertedCount,
    int UpdatedCount,
    int UnchangedCount,
    int CanonicalProjectedCount,
    int UnmappedAccountCount,
    int SkippedEchoCount);

public sealed class ConnectorUpsertPipeline(ILogger<ConnectorUpsertPipeline> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<UpsertPipelineSummary> UpsertAndProjectAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        SharedConnectionDataset? dataset,
        string datasetKey,
        IReadOnlyList<ConnectorPolledRecord> records,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(records);

        var catalogDef = ConnectorDatasetCatalog.Find(connection.PlatformType, datasetKey);
        if (string.Equals(connection.PlatformType, "MicrosoftGraph", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(catalogDef?.Direction, "LiveReadOnly", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(dataset?.Direction, "LiveReadOnly", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogInformation(
                "Skipping persistence for LiveReadOnly dataset {PlatformType}/{DatasetKey} on connection {ConnectionId}.",
                connection.PlatformType,
                datasetKey,
                connection.Id);
            return new UpsertPipelineSummary(0, 0, 0, 0, 0, 0);
        }

        var now = DateTimeOffset.UtcNow;
        var inserted = 0;
        var updated = 0;
        var unchanged = 0;
        var canonicalProjected = 0;
        var unmappedAccounts = 0;
        var skippedEcho = 0;
        var unchangedExternalIds = new List<string>();
        await using var orbit = OrbitDbContext.On(db);

        var existingRecords = await db.ConnectorRecords
            .Where(r => r.ConnectionId == connection.Id && r.DatasetKey == datasetKey)
            .ToListAsync(ct);

        var byExternalId = existingRecords
            .GroupBy(r => r.ExternalId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        foreach (var polled in records)
        {
            if (polled.IsEchoSkipped)
            {
                skippedEcho++;
                continue;
            }

            if (string.IsNullOrWhiteSpace(polled.ExternalId))
            {
                continue;
            }

            var externalId = polled.ExternalId.Trim();
            var normalizedPayload = NormalizeJsonPayload(polled.PayloadJson);
            var sha256 = ComputeSha256Hex(normalizedPayload);

            byExternalId.TryGetValue(externalId, out var existing);
            if (existing is not null &&
                existing.ArchivedAt is null &&
                string.Equals(existing.PayloadSha256, sha256, StringComparison.OrdinalIgnoreCase))
            {
                unchanged++;
                unchangedExternalIds.Add(externalId);
                continue;
            }

            var isNew = existing is null;
            var staged = existing ?? new SharedConnectorRecord
            {
                Id = Guid.NewGuid(),
                ConnectionId = connection.Id,
                PlatformType = connection.PlatformType,
                DatasetKey = datasetKey,
                ExternalId = externalId
            };

            staged.DatasetId = dataset?.Id;
            staged.PlatformType = connection.PlatformType;
            staged.PayloadSha256 = sha256;
            staged.PayloadJson = normalizedPayload;
            staged.SourceUpdatedAt = polled.SourceUpdatedAt;
            staged.SyncedAt = now;
            staged.ArchivedAt = null;

            if (isNew)
            {
                db.ConnectorRecords.Add(staged);
                byExternalId[externalId] = staged;
                inserted++;
            }
            else
            {
                updated++;
            }

            using var doc = JsonDocument.Parse(normalizedPayload);
            var root = doc.RootElement;

            var projection = await ProjectCanonicalAsync(
                db,
                orbit,
                connection,
                datasetKey,
                externalId,
                normalizedPayload,
                root,
                polled.SourceUpdatedAt,
                staged.Id,
                now,
                ct);

            staged.AccountId = projection.AccountId;
            staged.CanonicalEntityTable = projection.CanonicalEntityTable;
            staged.CanonicalEntityId = projection.CanonicalEntityId;

            if (projection.Projected)
            {
                canonicalProjected++;
            }

            if (projection.UnmappedAccount)
            {
                unmappedAccounts++;
            }

            AddAuditLog(
                db,
                action: isNew ? "ConnectorRecordInserted" : "ConnectorRecordUpdated",
                entityTable: "connector_records",
                entityId: staged.Id,
                diff: new
                {
                    connectionId = connection.Id,
                    platformType = connection.PlatformType,
                    datasetKey,
                    externalId,
                    payloadSha256 = sha256,
                    accountId = staged.AccountId,
                    canonicalEntityTable = staged.CanonicalEntityTable,
                    canonicalEntityId = staged.CanonicalEntityId
                },
                occurredAt: now);
        }

        if (unchangedExternalIds.Count > 0 && IsFlexeraReleaseNotes(connection.PlatformType, datasetKey))
        {
            await TouchUnchangedReleaseNotesAsync(db, unchangedExternalIds, now, ct);
        }

        if (string.Equals(connection.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase) &&
            datasetKey is "accounts" or "cases" or "contacts")
        {
            canonicalProjected += await ProjectNewlyMappedAsync(db, orbit, connection, datasetKey, existingRecords, now, ct);
        }

        if (string.Equals(connection.PlatformType, "ServiceNow", StringComparison.OrdinalIgnoreCase) && datasetKey == "cases")
        {
            await LinkCaseAssigneesAsync(db, ct);
            await ResolveCaseOriginsAsync(db, ct);
        }

        await OrbitDbContext.SaveChangesTogetherAsync(db, orbit, ct);

        return new UpsertPipelineSummary(
            InsertedCount: inserted,
            UpdatedCount: updated,
            UnchangedCount: unchanged,
            CanonicalProjectedCount: canonicalProjected,
            UnmappedAccountCount: unmappedAccounts,
            SkippedEchoCount: skippedEcho);
    }

    /// <summary>
    /// Stored ServiceNow records that were waiting for their account, and whose account has since been mapped on the
    /// mappings page, are projected again. Their customer, cases and contacts then link up without ServiceNow changing them.
    /// </summary>
    private async Task<int> ProjectNewlyMappedAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string datasetKey,
        IReadOnlyList<SharedConnectorRecord> stored,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // Records projected in this run that resolved already have an account, so only the unchanged waiting ones remain.
        var waiting = stored.Where(r => r.AccountId == null && r.ArchivedAt == null).ToList();
        if (waiting.Count == 0) return 0;

        var mapped = (await db.AccountIdentifiers.AsNoTracking()
                .Where(i => i.AccountId != null && i.ArchivedAt == null &&
                            (i.IdentifierType == "servicenow_account_id" || i.IdentifierType == "servicenow_acct_number"))
                .Select(i => i.IdentifierValue)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (mapped.Count == 0) return 0;

        var projected = 0;
        foreach (var record in waiting)
        {
            using var doc = JsonDocument.Parse(record.PayloadJson);
            var root = doc.RootElement;
            var accountRef = datasetKey == "accounts" ? GetString(root, "sys_id") ?? record.ExternalId : GetString(root, "account");
            if (string.IsNullOrWhiteSpace(accountRef) || !mapped.Contains(accountRef.Trim())) continue;

            var projection = await ProjectCanonicalAsync(
                db, orbit, connection, datasetKey, record.ExternalId, record.PayloadJson, root, record.SourceUpdatedAt, record.Id, now, ct);
            record.AccountId = projection.AccountId;
            record.CanonicalEntityTable = projection.CanonicalEntityTable;
            record.CanonicalEntityId = projection.CanonicalEntityId;
            if (projection.Projected) projected++;
        }

        return projected;
    }

    /// <summary>
    /// Links cases to the SAMSync user whose ServiceNow user ID matches the case's ServiceNow assignee. Runs on every
    /// ServiceNow case poll, so a user given their ServiceNow ID after their cases synced is linked without a re-sync.
    /// </summary>
    private static async Task LinkCaseAssigneesAsync(PlatformDbContext db, CancellationToken ct)
    {
        var unlinked = await db.Cases
            .Where(c => c.AssignedUserId == null && c.ServicenowAssignedToId != null && c.ArchivedAt == null)
            .ToListAsync(ct);
        if (unlinked.Count == 0) return;

        var snIds = unlinked.Select(c => c.ServicenowAssignedToId!).Distinct().ToList();
        var users = (await db.Users.AsNoTracking()
                .Where(u => u.ArchivedAt == null && u.ServicenowUserId != null && snIds.Contains(u.ServicenowUserId))
                .Select(u => new { u.Id, u.ServicenowUserId })
                .ToListAsync(ct))
            .GroupBy(u => u.ServicenowUserId!)
            .ToDictionary(g => g.Key, g => g.First().Id);

        foreach (var c in unlinked)
        {
            if (users.TryGetValue(c.ServicenowAssignedToId!, out var userId)) c.AssignedUserId = userId;
        }
    }

    /// <summary>Issue #439: the case's "Raised via" from what ServiceNow and SAMSync know (rule: <see cref="CaseOrigin.ForServiceNow"/>).</summary>
    private static async Task<string> ServiceNowCaseOriginAsync(PlatformDbContext db, SharedCase entity, JsonElement root, CancellationToken ct)
    {
        if (entity.RaisedVia is CaseOrigin.SamSync or CaseOrigin.Orbit) return entity.RaisedVia;
        var sysId = entity.ServicenowCaseId;
        var number = entity.CaseNumber;
        // ORBIT's own request is the proof; ServiceNow's correlation_id is a fallback, as a later update could replace it
        var askedByOrbit = (GetString(root, "correlation_id") ?? "").StartsWith("ORBIT|", StringComparison.Ordinal)
            || await db.OutboundSyncJobs.AsNoTracking().AnyAsync(j => j.SourceApp == "orbit" && j.ExternalId != null && (j.ExternalId == sysId || j.ExternalId == number), ct);
        var openedBy = entity.ServicenowOpenedById;
        var byUser = openedBy != null && (db.Users.Local.Any(u => u.ServicenowUserId == openedBy)
            || await db.Users.AsNoTracking().AnyAsync(u => u.ServicenowUserId == openedBy && u.ArchivedAt == null, ct));
        var byContact = openedBy != null && (db.Contacts.Local.Any(c => c.ServicenowContactId == openedBy)
            || await db.Contacts.AsNoTracking().AnyAsync(c => c.ServicenowContactId == openedBy, ct));
        return CaseOrigin.ForServiceNow(entity.RaisedVia, askedByOrbit, byUser, byContact, GetString(root, "contact_type"));
    }

    /// <summary>
    /// Issue #439: a ServiceNow case whose opener only later becomes known (a user given their ServiceNow ID, or a contact
    /// synced after the case) gets its "Raised via" without a re-sync. Same order as <see cref="CaseOrigin.ForServiceNow"/>.
    /// </summary>
    private static async Task ResolveCaseOriginsAsync(PlatformDbContext db, CancellationToken ct)
    {
        var open = await db.Cases
            .Where(c => c.ServicenowOpenedById != null && c.ArchivedAt == null
                        && (c.RaisedVia == CaseOrigin.Unknown || c.RaisedVia == CaseOrigin.ServiceNowCustomer))
            .ToListAsync(ct);
        if (open.Count == 0) return;

        var ids = open.Select(c => c.ServicenowOpenedById!).Distinct().ToList();
        var users = (await db.Users.AsNoTracking().Where(u => u.ArchivedAt == null && u.ServicenowUserId != null && ids.Contains(u.ServicenowUserId))
            .Select(u => u.ServicenowUserId!).ToListAsync(ct)).ToHashSet();
        var contacts = (await db.Contacts.AsNoTracking().Where(c => c.ServicenowContactId != null && ids.Contains(c.ServicenowContactId))
            .Select(c => c.ServicenowContactId!).ToListAsync(ct)).ToHashSet();

        foreach (var c in open)
        {
            if (users.Contains(c.ServicenowOpenedById!)) c.RaisedVia = CaseOrigin.ServiceNowTeam;
            else if (contacts.Contains(c.ServicenowOpenedById!)) c.RaisedVia = CaseOrigin.ServiceNowCustomer;
        }
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectCanonicalAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string datasetKey,
        string externalId,
        string rawPayloadJson,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        Guid stagedRecordId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var platform = connection.PlatformType.Trim();
        var key = datasetKey.Trim().ToLowerInvariant();

        if (string.Equals(platform, "ServiceNow", StringComparison.OrdinalIgnoreCase))
        {
            return key switch
            {
                "accounts" => await ProjectServiceNowAccountAsync(db, connection, externalId, root, now, ct),
                "contacts" => await ProjectServiceNowContactAsync(db, connection, externalId, root, now, ct),
                "cases" => await ProjectServiceNowCaseAsync(db, connection, externalId, root, sourceUpdatedAt, now, ct),
                _ => (connection.AccountId, "shared.connector_records", stagedRecordId, false, false)
            };
        }

        if (string.Equals(platform, "SnowAtlas", StringComparison.OrdinalIgnoreCase))
        {
            return key switch
            {
                SnowAtlasDatasets.TechnicalHealth => await ProjectSnowAtlasTechnicalHealthAsync(db, orbit, connection, externalId, rawPayloadJson, now, ct),
                _ => (connection.AccountId, "shared.connector_records", stagedRecordId, false, false)
            };
        }

        if (string.Equals(platform, "SnowSLM", StringComparison.OrdinalIgnoreCase))
        {
            return key switch
            {
                SnowSlmDatasets.Customers => await ProjectSnowSlmCustomerAsync(db, connection, externalId, root, sourceUpdatedAt, now, ct),
                SnowSlmDatasets.TechnicalHealth => await ProjectSnowSlmTechnicalHealthAsync(db, orbit, connection, externalId, rawPayloadJson, now, ct),
                SnowSlmDatasets.HealthMetrics => await ProjectSnowSlmHealthMetricsAsync(db, orbit, connection, externalId, rawPayloadJson, root, sourceUpdatedAt, now, ct),
                _ => (connection.AccountId, "shared.connector_records", stagedRecordId, false, false)
            };
        }

        if (string.Equals(platform, "Aternity", StringComparison.OrdinalIgnoreCase) && key == "device_health")
        {
            return await ProjectAternityDeviceHealthAsync(db, orbit, connection, externalId, rawPayloadJson, root, sourceUpdatedAt, now, ct);
        }

        if (string.Equals(platform, "FlexeraOne", StringComparison.OrdinalIgnoreCase) && key == "inventory_summary")
        {
            return await ProjectFlexeraInventoryAsync(db, orbit, connection, externalId, rawPayloadJson, root, sourceUpdatedAt, now, ct);
        }

        if (string.Equals(platform, FlexeraCommunityConnectorAdapter.Platform, StringComparison.OrdinalIgnoreCase) && key == "cases")
        {
            return await ProjectFlexeraCaseAsync(db, connection, externalId, root, sourceUpdatedAt, now, ct);
        }

        if (IsFlexeraReleaseNotes(platform, key))
        {
            return ProjectFlexeraReleaseNote(db, connection, externalId, root, now, await FindReleaseNoteAsync(db, externalId, ct));
        }

        // CustomRest or unknown datasets stay in staging shared.connector_records
        return (connection.AccountId, "shared.connector_records", stagedRecordId, false, false);
    }

    private const string FlexeraCaseSource = "Flexera";

    private static readonly string[] ClosedFlexeraStatuses = ["Closed", "Resolved", "Cancelled", "Canceled", "Solved"];

    /// <summary>
    /// A Flexera Community case (FlexeraCommunity / cases) into shared.cases, keyed by case_source 'Flexera' + vendor_case_ref
    /// (the Flexera case number). case_number gets the same number unless another case already uses it (it is unique across
    /// all sources). The case belongs to the connection's account, if the connection has one; there is no per-case account
    /// mapping yet. Fields the read didn't include keep their previous values.
    /// </summary>
    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectFlexeraCaseAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        string externalId,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var number = GetString(root, "caseNumber") ?? externalId;

        var existing = db.Cases.Local.FirstOrDefault(c => c.CaseSource == FlexeraCaseSource && c.VendorCaseRef == number)
            ?? await db.Cases.FirstOrDefaultAsync(c => c.CaseSource == FlexeraCaseSource && c.VendorCaseRef == number, ct);

        var isNew = existing is null;
        var entity = existing ?? new SharedCase
        {
            Id = Guid.NewGuid(),
            CaseSource = FlexeraCaseSource,
            VendorName = "Flexera",
            VendorCaseRef = number,
            OpenedAt = GetDateTimeOffset(root, "createdDate") ?? sourceUpdatedAt ?? now,
            CreatedAt = now,
        };

        if (isNew)
        {
            var numberTaken = db.Cases.Local.Any(c => c.CaseNumber == number)
                || await db.Cases.AnyAsync(c => c.CaseNumber == number, ct);
            if (!numberTaken)
            {
                entity.CaseNumber = number;
            }
        }

        if (connection.AccountId.HasValue && !entity.AccountId.HasValue)
        {
            entity.AccountId = connection.AccountId;
        }

        var status = GetString(root, "status");
        var isClosed = GetBool(root, "isClosed")
            ?? (status is null ? null : ClosedFlexeraStatuses.Any(s => status.Contains(s, StringComparison.OrdinalIgnoreCase)));

        entity.VendorName = "Flexera";
        entity.IsVendorCase = true;
        entity.RaisedVia = CaseOrigin.Vendor;
        if (entity.AnonymisedAt is null)   // issue #580: never written back once removed under retention
        {
            entity.ShortDescription = Clip(GetString(root, "subject"), 1000) ?? entity.ShortDescription;
            entity.Description = GetString(root, "description") ?? entity.Description;
        }
        entity.State = Clip(status, 200) ?? (string.IsNullOrWhiteSpace(entity.State) ? "Open" : entity.State);
        entity.Priority = Clip(GetString(root, "priority", "severity"), 200) ?? entity.Priority;
        entity.IsActive = SharedCase.ActiveFor(entity.State, !isClosed ?? entity.IsActive);
        entity.OpenedAt = GetDateTimeOffset(root, "createdDate") ?? entity.OpenedAt;
        entity.ClosedAt = GetDateTimeOffset(root, "closedDate") ?? (isClosed == true ? entity.ClosedAt ?? sourceUpdatedAt ?? now : entity.ClosedAt);
        entity.UpdatedAt = now;

        if (isNew)
        {
            db.Cases.Add(entity);
        }

        AddAuditLog(
            db,
            isNew ? "CaseCreatedFromConnector" : "CaseUpdatedFromConnector",
            "cases",
            entity.Id,
            new { connectionId = connection.Id, vendor = "Flexera", vendorCaseRef = number, state = entity.State },
            now);

        return (entity.AccountId, "shared.cases", entity.Id, true, false);
    }

    private static string? Clip(string? value, int max)
        => value is null || value.Length <= max ? value : value[..max];

    private static bool IsFlexeraReleaseNotes(string? platformType, string? datasetKey)
        => string.Equals(platformType?.Trim(), "FlexeraDocs", StringComparison.OrdinalIgnoreCase) &&
           string.Equals(datasetKey?.Trim(), FlexeraDatasets.ReleaseNotes, StringComparison.OrdinalIgnoreCase);

    private static async Task<SharedVendorReleaseNote?> FindReleaseNoteAsync(PlatformDbContext db, string url, CancellationToken ct)
        => db.VendorReleaseNotes.Local.FirstOrDefault(n => n.Url == url)
           ?? await db.VendorReleaseNotes.FirstOrDefaultAsync(n => n.Url == url, ct);

    /// <summary>
    /// A Flexera release notes page (dataset release_notes) into shared.vendor_release_notes, keyed by URL.
    /// last_checked_at moves on every read; last_changed_at only when the page's text hash changes.
    /// Release notes belong to no customer, so the row has no account.
    /// </summary>
    private static (Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount) ProjectFlexeraReleaseNote(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        string externalId,
        JsonElement root,
        DateTimeOffset now,
        SharedVendorReleaseNote? existing)
    {
        var url = GetString(root, "url") ?? externalId;
        var hash = GetString(root, "contentSha256") ?? string.Empty;

        var isNew = existing is null;
        var note = existing ?? new SharedVendorReleaseNote
        {
            Id = Guid.NewGuid(),
            Vendor = "Flexera",
            Url = url,
            FirstSeenAt = now,
            LastChangedAt = now,
        };

        if (!isNew && !string.Equals(note.ContentSha256, hash, StringComparison.OrdinalIgnoreCase))
        {
            note.LastChangedAt = now;
        }

        note.ConnectionId = connection.Id;
        note.ProductSlug = GetString(root, "productSlug") ?? note.ProductSlug;
        note.ProductName = GetString(root, "productName") ?? note.ProductName;
        note.PageSlug = GetString(root, "pageSlug") ?? note.PageSlug;
        note.Title = GetString(root, "title") ?? note.Title;
        note.ContentText = GetString(root, "contentText") ?? string.Empty;
        note.ContentHtml = GetString(root, "contentHtml") ?? string.Empty;
        note.ContentSha256 = hash;
        note.LastCheckedAt = now;

        if (isNew)
        {
            db.VendorReleaseNotes.Add(note);
        }

        return (null, "shared.vendor_release_notes", note.Id, true, false);
    }

    /// <summary>Pages read again with nothing changed skip projection, but still count as checked.</summary>
    private static async Task TouchUnchangedReleaseNotesAsync(PlatformDbContext db, List<string> urls, DateTimeOffset now, CancellationToken ct)
    {
        var notes = await db.VendorReleaseNotes.Where(n => urls.Contains(n.Url)).ToListAsync(ct);
        foreach (var note in notes)
        {
            note.LastCheckedAt = now;
        }
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectServiceNowAccountAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        string externalId,
        JsonElement root,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var sysId = GetString(root, "sys_id") ?? externalId;
        var number = GetString(root, "number");
        var name = GetString(root, "name") ?? number ?? sysId;
        var accountManager = GetString(root, "u_account_manager");

        var accountId = await ResolveAccountIdAsync(
                db,
                connection,
                [
                    ("servicenow_account_id", sysId),
                    ("servicenow_acct_number", number)
                ],
                ct)
            ?? connection.AccountId;
        var account = accountId is Guid aid
            ? db.Accounts.Local.FirstOrDefault(a => a.Id == aid) ?? await db.Accounts.FirstOrDefaultAsync(a => a.Id == aid, ct)
            : null;

        if (account is null)
        {
            // ServiceNow never creates SAMSync customers (2026-12-21). The account waits on the ServiceNow account
            // mappings page, where someone maps it to an existing customer or creates one from it.
            await UpsertAccountIdentifierAsync(db, null, "servicenow_account_id", sysId, name, connection.TenantOrSiteKey, isPrimary: true, now, ct);
            return (null, null, null, false, true);
        }

        // The customer's name is SAMSync's, not ServiceNow's: it may have been mapped to a customer with a different name.
        account.ServicenowAccountId ??= sysId;
        // Once someone has set the account manager by hand in SAMSync or ORBIT, theirs wins over ServiceNow's (owner decision, 22 Dec; db/056)
        if (!string.IsNullOrWhiteSpace(accountManager) && account.AccountManagerSetLocallyAt is null)
        {
            account.AccountManager = accountManager;
        }
        account.UpdatedAt = now;

        AddAuditLog(
            db,
            "AccountUpdatedFromConnector",
            "accounts",
            account.Id,
            new { connectionId = connection.Id, servicenowAccountId = sysId, name = account.Name, number },
            now);

        await UpsertAccountIdentifierAsync(
            db,
            account.Id,
            "servicenow_account_id",
            sysId,
            name,
            connection.TenantOrSiteKey,
            isPrimary: true,
            now,
            ct);

        if (!string.IsNullOrWhiteSpace(number))
        {
            await UpsertAccountIdentifierAsync(
                db,
                account.Id,
                "servicenow_acct_number",
                number,
                name,
                connection.TenantOrSiteKey,
                isPrimary: false,
                now,
                ct);
        }

        return (account.Id, "shared.accounts", account.Id, true, false);
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectServiceNowContactAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        string externalId,
        JsonElement root,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var sysId = GetString(root, "sys_id") ?? externalId;
        var accountRef = GetString(root, "account");
        var resolvedAccountId = await ResolveAccountIdAsync(
            db,
            connection,
            [
                ("servicenow_account_id", accountRef),
                ("servicenow_acct_number", accountRef)
            ],
            ct);

        if (!resolvedAccountId.HasValue)
        {
            return (null, null, null, false, true);
        }

        var email = GetString(root, "email");
        var fullName = GetString(root, "name") ?? email ?? sysId;
        var title = GetString(root, "title");

        var contact = db.Contacts.Local.FirstOrDefault(c => c.ServicenowContactId == sysId)
            ?? await db.Contacts.FirstOrDefaultAsync(c => c.ServicenowContactId == sysId, ct);

        if (contact is null && !string.IsNullOrWhiteSpace(email))
        {
            contact = db.Contacts.Local.FirstOrDefault(c =>
                    c.AccountId == resolvedAccountId.Value &&
                    string.Equals(c.Email, email, StringComparison.OrdinalIgnoreCase))
                ?? await db.Contacts.FirstOrDefaultAsync(
                    c => c.AccountId == resolvedAccountId.Value && c.Email != null && c.Email.ToLower() == email.ToLower(),
                    ct);
        }

        // Issue #580: an anonymised contact never gets ServiceNow's copy of their details back
        if (contact?.AnonymisedAt is not null) return (contact.AccountId, "shared.contacts", contact.Id, false, false);

        var isNew = contact is null;
        if (contact is null)
        {
            contact = new SharedContact
            {
                Id = Guid.NewGuid(),
                AccountId = resolvedAccountId.Value,
                FullName = fullName,
                Email = email,
                JobRole = title,
                ServicenowContactId = sysId,
                IsImportedUser = true,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.Contacts.Add(contact);
        }
        else
        {
            contact.AccountId = resolvedAccountId.Value;
            contact.FullName = fullName;
            if (!string.IsNullOrWhiteSpace(email)) contact.Email = email;
            if (!string.IsNullOrWhiteSpace(title)) contact.JobRole = title;
            contact.ServicenowContactId ??= sysId;
            contact.IsImportedUser = true;
            contact.UpdatedAt = now;
        }

        AddAuditLog(
            db,
            isNew ? "ContactCreatedFromConnector" : "ContactUpdatedFromConnector",
            "contacts",
            contact.Id,
            new { connectionId = connection.Id, accountId = contact.AccountId, servicenowContactId = sysId, email },
            now);

        return (resolvedAccountId.Value, "shared.contacts", contact.Id, true, false);
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectServiceNowCaseAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        string externalId,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var sysId = GetString(root, "sys_id") ?? externalId;
        var number = GetString(root, "number");
        var accountRef = GetString(root, "account");
        var contactRef = GetString(root, "contact");
        var assignedToRef = GetString(root, "assigned_to");

        var resolvedAccountId = await ResolveAccountIdAsync(
            db,
            connection,
            [
                ("servicenow_account_id", accountRef),
                ("servicenow_acct_number", accountRef)
            ],
            ct);

        Guid? contactId = null;
        if (!string.IsNullOrWhiteSpace(contactRef))
        {
            contactId = db.Contacts.Local.FirstOrDefault(c => c.ServicenowContactId == contactRef)?.Id
                ?? await db.Contacts.AsNoTracking()
                    .Where(c => c.ServicenowContactId == contactRef)
                    .Select(c => (Guid?)c.Id)
                    .FirstOrDefaultAsync(ct);
        }

        Guid? assignedUserId = null;
        if (!string.IsNullOrWhiteSpace(assignedToRef))
        {
            assignedUserId = db.Users.Local.FirstOrDefault(u => u.ServicenowUserId == assignedToRef)?.Id
                ?? await db.Users.AsNoTracking()
                    .Where(u => u.ServicenowUserId == assignedToRef)
                    .Select(u => (Guid?)u.Id)
                    .FirstOrDefaultAsync(ct);
        }

        var existingCase = db.Cases.Local.FirstOrDefault(c => c.ServicenowCaseId == sysId)
            ?? await db.Cases.FirstOrDefaultAsync(c => c.ServicenowCaseId == sysId, ct);

        // Matching on the case number is only for a case SAMSync raised and that has no sys_id yet. A case that already
        // belongs to another ServiceNow record (or is demo data with the same number) is never taken over.
        if (existingCase is null && !string.IsNullOrWhiteSpace(number))
        {
            // Never a vendor case: those can't carry a ServiceNow ID (db/024), and they aren't this ServiceNow case.
            existingCase = db.Cases.Local.FirstOrDefault(c => c.CaseNumber == number && c.ServicenowCaseId == null && c.CaseSource != FlexeraCaseSource && !c.IsVendorCase)
                ?? await db.Cases.FirstOrDefaultAsync(c => c.CaseNumber == number && c.ServicenowCaseId == null && c.CaseSource != FlexeraCaseSource && !c.IsVendorCase, ct);
        }

        var isNew = existingCase is null;
        var entity = existingCase ?? new SharedCase
        {
            Id = Guid.NewGuid(),
            CaseSource = "ServiceNow",
            ServicenowCaseId = sysId,
            OpenedAt = GetDateTimeOffset(root, "opened_at") ?? sourceUpdatedAt ?? now,
            CreatedAt = now
        };

        if (resolvedAccountId.HasValue) entity.AccountId = resolvedAccountId.Value;
        // Issue #580: a case anonymised under retention keeps its free text and contact removed
        var anonymised = entity.AnonymisedAt is not null;
        if (contactId.HasValue && !anonymised) entity.ContactId = contactId.Value;
        // ServiceNow owns who a case is assigned to. Keep its user even when they have no SAMSync user yet, and clear a
        // stale link when ServiceNow reassigns the case to someone we can't resolve (LinkCaseAssigneesAsync links them later).
        if (TryGetPropertyIgnoreCase(root, "assigned_to", out _))
        {
            entity.ServicenowAssignedToId = assignedToRef;
            entity.ServicenowAssignedToName = assignedToRef is null ? null : GetDisplayString(root, "assigned_to");
            entity.AssignedUserId = assignedUserId;
        }

        entity.CaseSource = "ServiceNow";
        entity.ServicenowCaseId = sysId;
        if (!string.IsNullOrWhiteSpace(number)) entity.CaseNumber = number;
        entity.ServicenowOpenedById = GetString(root, "opened_by") ?? entity.ServicenowOpenedById;
        entity.RaisedVia = await ServiceNowCaseOriginAsync(db, entity, root, ct);
        entity.Priority = MapServiceNowPriority(GetString(root, "priority")) ?? entity.Priority;
        entity.State = MapServiceNowCaseState(GetDisplayString(root, "state"))
            ?? (string.IsNullOrWhiteSpace(entity.State) ? "Open" : entity.State);
        entity.IsActive = SharedCase.ActiveFor(entity.State, GetBool(root, "active") ?? entity.IsActive);
        entity.AssignmentGroup = GetDisplayString(root, "assignment_group") ?? entity.AssignmentGroup;
        if (!anonymised)
        {
            entity.ShortDescription = GetString(root, "short_description") ?? entity.ShortDescription;
            entity.Description = GetString(root, "description") ?? entity.Description;
            entity.CloseNotes = GetString(root, "close_notes") ?? entity.CloseNotes;
            entity.CustomerReference = GetString(root, "u_customer_ref") ?? entity.CustomerReference;
        }
        entity.OpenedAt = GetDateTimeOffset(root, "opened_at") ?? entity.OpenedAt;
        entity.ResolvedAt = GetDateTimeOffset(root, "resolved_at") ?? entity.ResolvedAt;
        entity.ClosedAt = GetDateTimeOffset(root, "closed_at") ?? entity.ClosedAt;
        // A case that lives in ServiceNow is ours, not a vendor's: the sync owns its SN ID and "Updated On SN".
        entity.IsVendorCase = false;
        entity.ServicenowUpdatedAt = GetDateTimeOffset(root, "sys_updated_on") ?? sourceUpdatedAt ?? entity.ServicenowUpdatedAt;
        entity.UpdatedAt = now;

        if (isNew)
        {
            db.Cases.Add(entity);
        }

        AddAuditLog(
            db,
            isNew ? "CaseCreatedFromConnector" : "CaseUpdatedFromConnector",
            "cases",
            entity.Id,
            new { connectionId = connection.Id, servicenowCaseId = sysId, caseNumber = entity.CaseNumber, state = entity.State },
            now);

        return (entity.AccountId, "shared.cases", entity.Id, true, false);
    }

    /// <summary>
    /// A Snow Atlas reading (technical_health) is stored as Snow Atlas returned it, for ORBIT to score: one orbit.platform_checks row per
    /// read with the whole reading in detail_json, the raw counts in summary_json and the Extenders in extender_agents_json, plus the tenant
    /// ID in shared.account_identifiers, and that day's device counts in orbit.account_metrics_daily (scores left for ORBIT).
    /// Nothing is scored, trended or raised here (2026-12-16): ORBIT works the scores out.
    /// The connection's own account wins, because each Snow Atlas connection belongs to one customer.
    /// </summary>
    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectSnowAtlasTechnicalHealthAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string externalId,
        string rawPayloadJson,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var tenantId = connection.TenantOrSiteKey?.Trim() is { Length: > 0 } t ? t : externalId;
        var accountId = connection.AccountId
            ?? await ResolveAccountIdAsync(db, connection, [("snow_atlas_tenant_id", tenantId)], ct);

        await UpsertAccountIdentifierAsync(db, accountId, "snow_atlas_tenant_id", tenantId, connection.ConnectionName, null, isPrimary: true, now, ct);

        if (!accountId.HasValue)
        {
            return (null, null, null, false, true);
        }

        JsonObject reading;
        try
        {
            reading = JsonNode.Parse(rawPayloadJson) as JsonObject ?? throw new JsonException("Not an object");
        }
        catch (JsonException)
        {
            // Kept in connector_records only; nothing else changes
            logger.LogWarning("Snow Atlas reading for connection {ConnectionId} isn't a JSON object, so it was only staged.", connection.Id);
            return (accountId.Value, null, null, false, false);
        }

        static int? Count(JsonObject o, string key) =>
            o[key] is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : null;

        // The counts ORBIT and reports need most, pulled out so they can be read without opening the whole reading
        var counts = new JsonObject
        {
            ["total"] = Count(reading, "total"),
            ["reporting"] = Count(reading, "reporting"),
            ["reportingDays"] = Count(reading, "reportingDays"),
            ["old90"] = Count(reading, "old90"),
            ["newestScan"] = reading["newestScan"] is JsonValue ns && ns.TryGetValue<string>(out var scan) ? scan : null,
            ["errors"] = reading["errors"] is JsonObject e ? new JsonArray(e.Select(x => (JsonNode?)JsonValue.Create(x.Key)).ToArray()) : new JsonArray(),
        };

        var check = new OrbitPlatformCheck
        {
            Id = Guid.NewGuid(),
            AccountId = accountId.Value,
            ConnectionId = connection.Id,
            SourcePlatform = "SnowAtlas",
            Status = "Unknown",   // not scored here: ORBIT decides the health
            CheckedAt = now,
            StaleDeviceCount = Count(reading, "old90") ?? 0,
            QuarantineCount = 0,
            SummaryJson = counts.ToJsonString(),
            ExtenderAgentsJson = reading["extenders"] is JsonArray ex ? ex.ToJsonString() : "[]",
            DetailJson = rawPayloadJson
        };
        orbit.PlatformChecks.Add(check);

        // Today's device counts for the customer, so SAMSync, reports and ORBIT can read them without opening the reading.
        // Only when the inventory part of the read worked. The scores are left for ORBIT to fill (null here, and a later
        // reading on the same day never clears a score ORBIT has written).
        if (Count(reading, "total") is int total)
        {
            var breakdown = new JsonObject
            {
                ["source"] = "SnowAtlas",
                ["platformCheckId"] = check.Id.ToString(),
                ["checkedAt"] = now.ToString("O"),
                ["reportingDays"] = Count(reading, "reportingDays"),
                ["seen"] = reading["seen"] is JsonObject seen ? seen.DeepClone() : null,
                ["newestScan"] = counts["newestScan"]?.DeepClone(),
                ["agentsChecked"] = Count(reading, "agentsChecked"),
                ["extenders"] = reading["extenders"] is JsonArray exs ? exs.Count : null,
                ["connectors"] = reading["connectors"] is JsonArray cons ? cons.Count : null,
                ["errors"] = counts["errors"]?.DeepClone(),
            };
            await UpsertDailyMetricAsync(orbit, accountId.Value, connection.Id, DateOnly.FromDateTime(now.UtcDateTime), "SnowAtlas",
                totalDevices: total,
                activeDevices: Math.Min(Count(reading, "reporting") ?? 0, total),
                staleDevices: Count(reading, "old90") ?? 0,
                breakdownJson: breakdown.ToJsonString(),
                ct);
            await SnowAtlasAccountFill.FillDeviceCountAsync(db, accountId.Value, total, now, ct);
        }

        // Only when the licences part of the read worked, so a failed read never marks every licence ended
        if (reading["licences"] is JsonArray licences && !(reading["errors"] is JsonObject failed && failed.ContainsKey("licences")))
        {
            await SnowAtlasAccountFill.FillLicencesAsync(db, accountId.Value, licences, now, ct);
            // Issue #548: the day's licence position per publisher. Required and shortfall only when the compliance part worked
            var compliance = reading["compliance"] is JsonArray c && !(reading["errors"] is JsonObject bad && bad.ContainsKey("compliance")) ? c : null;
            await SnowAtlasAccountFill.FillLicencePositionsAsync(db, accountId.Value, connection.Id, licences, compliance, now, ct);
        }

        return (accountId.Value, "orbit.platform_checks", check.Id, true, false);
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectSnowSlmCustomerAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        string externalId,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var customerId = GetString(root, "customerId", "id") ?? externalId;
        var customerName = GetString(root, "customerName", "name");
        var serverName = GetString(root, "serverName");
        var appVersion = GetString(root, "appVersion");

        var resolvedAccountId = await ResolveAccountIdAsync(
            db,
            connection,
            [
                ("snow_slm_customer_id", customerId),
                ("snow_slm_customer_name", customerName)
            ],
            ct);

        var idEntity = await UpsertAccountIdentifierAsync(
            db,
            resolvedAccountId,
            "snow_slm_customer_id",
            customerId,
            customerName,
            connection.TenantOrSiteKey,
            isPrimary: true,
            now,
            ct);

        if (!string.IsNullOrWhiteSpace(customerName))
        {
            await UpsertAccountIdentifierAsync(
                db,
                resolvedAccountId,
                "snow_slm_customer_name",
                customerName,
                customerName,
                connection.TenantOrSiteKey,
                isPrimary: false,
                now,
                ct);
        }

        if (!string.IsNullOrWhiteSpace(serverName))
        {
            var server = db.MasterServers.Local.FirstOrDefault(s =>
                    string.Equals(s.ServerName, serverName, StringComparison.OrdinalIgnoreCase))
                ?? await db.MasterServers.FirstOrDefaultAsync(s => s.ServerName == serverName, ct);

            if (server is null)
            {
                server = new SamMasterServer
                {
                    Id = Guid.NewGuid(),
                    AccountId = resolvedAccountId,
                    ConnectionId = connection.Id,
                    ServerName = serverName,
                    ServerOwner = "Softcat Owned",
                    ServerPurpose = "SLM",
                    AppVersion = appVersion,
                    LastTelemetryAt = sourceUpdatedAt ?? now,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                db.MasterServers.Add(server);
            }
            else
            {
                if (resolvedAccountId.HasValue)
                {
                    if (server.AccountId.HasValue && server.AccountId.Value != resolvedAccountId.Value)
                    {
                        server.HostingType = "SPE";
                    }
                    else
                    {
                        server.AccountId = resolvedAccountId.Value;
                    }
                }
                server.ConnectionId = connection.Id;
                if (!string.IsNullOrWhiteSpace(appVersion)) server.AppVersion = appVersion;
                server.LastTelemetryAt = sourceUpdatedAt ?? now;
                server.UpdatedAt = now;
            }

            if (resolvedAccountId.HasValue)
            {
                var linked = db.ServerAccounts.Local.Any(sa => sa.ServerId == server.Id && sa.AccountId == resolvedAccountId.Value)
                    || await db.ServerAccounts.AnyAsync(sa => sa.ServerId == server.Id && sa.AccountId == resolvedAccountId.Value, ct);
                if (!linked)
                {
                    db.ServerAccounts.Add(new SamServerAccount
                    {
                        ServerId = server.Id,
                        AccountId = resolvedAccountId.Value,
                        CreatedAt = now
                    });
                }
            }

            return (resolvedAccountId, "samsync.master_servers", server.Id, true, false);
        }

        if (resolvedAccountId.HasValue)
        {
            return (resolvedAccountId, "shared.account_identifiers", idEntity.Id, true, false);
        }

        return (null, null, null, false, true);
    }

    /// <summary>
    /// Modernised Snow SLM technical health reading, mirroring Snow Atlas:
    /// stores the raw reading in orbit.platform_checks (Status="Unknown" so ORBIT owns scoring),
    /// upserts orbit.account_metrics_daily, fills account device_count (never overwriting hand-typed values),
    /// and optionally fills licences into account products/renewals when included in the reading.
    /// </summary>
    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectSnowSlmTechnicalHealthAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string externalId,
        string rawPayloadJson,
        DateTimeOffset now,
        CancellationToken ct)
    {
        JsonObject reading;
        try
        {
            reading = JsonNode.Parse(rawPayloadJson) as JsonObject ?? throw new JsonException("Not an object");
        }
        catch (JsonException)
        {
            logger.LogWarning("SnowSLM reading for connection {ConnectionId} isn't a JSON object, so it was only staged.", connection.Id);
            return (connection.AccountId, null, null, false, false);
        }

        static int? Count(JsonObject o, string key) =>
            o[key] is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 ? n : null;
        static string? Str(JsonObject o, string key) =>
            o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

        var cid = Str(reading, "customerId") ?? connection.TenantOrSiteKey?.Trim() ?? externalId;
        var customerName = Str(reading, "customerName");

        Guid? accountId;
        if (!connection.IsSpeShared && connection.AccountId.HasValue)
        {
            accountId = connection.AccountId.Value;
        }
        else
        {
            accountId = await ResolveAccountIdAsync(
                db,
                connection,
                [
                    ("snow_slm_customer_id", cid),
                    ("snow_slm_customer_name", customerName)
                ],
                ct) ?? (connection.IsSpeShared ? null : connection.AccountId);
        }

        if (!string.IsNullOrWhiteSpace(cid))
        {
            await UpsertAccountIdentifierAsync(db, accountId, "snow_slm_customer_id", cid, customerName ?? connection.ConnectionName, connection.TenantOrSiteKey, isPrimary: true, now, ct);
        }
        if (!string.IsNullOrWhiteSpace(customerName))
        {
            await UpsertAccountIdentifierAsync(db, accountId, "snow_slm_customer_name", customerName, customerName, connection.TenantOrSiteKey, isPrimary: false, now, ct);
        }

        if (!accountId.HasValue)
        {
            return (null, null, null, false, true);
        }

        var counts = new JsonObject
        {
            ["customerId"] = cid,
            ["total"] = Count(reading, "total"),
            ["inactive"] = Count(reading, "inactive"),
            ["quarantined"] = Count(reading, "quarantined"),
            ["reporting"] = Count(reading, "reporting"),
            ["reportingDays"] = Count(reading, "reportingDays"),
            ["old90"] = Count(reading, "old90"),
            ["usersCount"] = Count(reading, "usersCount"),
            ["applicationsCount"] = Count(reading, "applicationsCount"),
            ["licencesCount"] = Count(reading, "licencesCount"),
            ["newestScan"] = Str(reading, "newestScan"),
            ["errors"] = reading["errors"] is JsonObject e ? new JsonArray(e.Select(x => (JsonNode?)JsonValue.Create(x.Key)).ToArray()) : new JsonArray(),
        };

        var check = new OrbitPlatformCheck
        {
            Id = Guid.NewGuid(),
            AccountId = accountId.Value,
            ConnectionId = connection.Id,
            SourcePlatform = "SnowSLM",
            Status = "Unknown",
            CheckedAt = now,
            StaleDeviceCount = Count(reading, "old90") ?? 0,
            QuarantineCount = Count(reading, "quarantined") ?? 0,
            SummaryJson = counts.ToJsonString(),
            DetailJson = rawPayloadJson
        };
        orbit.PlatformChecks.Add(check);

        if (Count(reading, "total") is int total)
        {
            var breakdown = new JsonObject
            {
                ["source"] = "SnowSLM",
                ["platformCheckId"] = check.Id.ToString(),
                ["checkedAt"] = now.ToString("O"),
                ["customerId"] = cid,
                ["reportingDays"] = Count(reading, "reportingDays"),
                ["seen"] = reading["seen"] is JsonObject seen ? seen.DeepClone() : null,
                ["newestScan"] = counts["newestScan"]?.DeepClone(),
                ["agentsChecked"] = Count(reading, "agentsChecked"),
                ["usersCount"] = Count(reading, "usersCount"),
                ["applicationsCount"] = Count(reading, "applicationsCount"),
                ["licencesCount"] = Count(reading, "licencesCount"),
                ["errors"] = counts["errors"]?.DeepClone(),
            };
            await UpsertDailyMetricAsync(
                orbit,
                accountId.Value,
                connection.Id,
                DateOnly.FromDateTime(now.UtcDateTime),
                "SnowSLM",
                totalDevices: total,
                activeDevices: Math.Min(Count(reading, "reporting") ?? 0, total),
                staleDevices: Count(reading, "old90") ?? 0,
                breakdownJson: breakdown.ToJsonString(),
                ct);
            await SnowAtlasAccountFill.FillDeviceCountAsync(db, accountId.Value, total, now, ct, source: "SnowSLM");
        }

        if (reading["licences"] is JsonArray licences && !(reading["errors"] is JsonObject failed && failed.ContainsKey("licences")))
        {
            await SnowAtlasAccountFill.FillLicencesAsync(
                db,
                accountId.Value,
                licences,
                now,
                ct,
                source: "SnowSLM",
                catalogueSet: "Snow License Manager",
                notePrefix: "From Snow SLM licence ");
        }

        return (accountId.Value, "orbit.platform_checks", check.Id, true, false);
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectSnowSlmHealthMetricsAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string externalId,
        string rawPayloadJson,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var customerId = GetString(root, "customerId") ?? externalId;
        var resolvedAccountId = await ResolveAccountIdAsync(
            db,
            connection,
            [
                ("snow_slm_customer_id", customerId),
                ("snow_slm_customer_name", GetString(root, "customerName"))
            ],
            ct);

        if (!resolvedAccountId.HasValue)
        {
            return (null, null, null, false, true);
        }

        var totalDevices = GetInt(root, "totalDevices") ?? 0;
        var activeDevices = GetInt(root, "activeDevices") ?? 0;
        var staleDevices = GetInt(root, "staleDevices") ?? 0;
        var quarantineCount = GetInt(root, "quarantineCount") ?? 0;
        var detailJson = GetRawJsonOrDefault(root, "details", rawPayloadJson);

        var check = new OrbitPlatformCheck
        {
            Id = Guid.NewGuid(),
            AccountId = resolvedAccountId.Value,
            ConnectionId = connection.Id,
            SourcePlatform = "SnowSLM",
            Status = quarantineCount > 0 || staleDevices > 0 ? "Warning" : "Healthy",
            CheckedAt = now,
            StaleDeviceCount = staleDevices,
            QuarantineCount = quarantineCount,
            SummaryJson = rawPayloadJson,
            DetailJson = detailJson
        };
        orbit.PlatformChecks.Add(check);

        var metricDate = DateOnly.FromDateTime((sourceUpdatedAt ?? now).UtcDateTime);
        await UpsertDailyMetricAsync(
            orbit,
            resolvedAccountId.Value,
            connection.Id,
            metricDate,
            "SnowSLM",
            totalDevices,
            activeDevices,
            staleDevices,
            breakdownJson: detailJson,
            ct);

        await EmitSignalsFromPayloadAsync(orbit, resolvedAccountId.Value, check.Id, root, now);

        return (resolvedAccountId.Value, "orbit.platform_checks", check.Id, true, false);
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectAternityDeviceHealthAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string externalId,
        string rawPayloadJson,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var accountCode = GetString(root, "accountCode") ?? externalId;
        var resolvedAccountId = await ResolveAccountIdAsync(
            db,
            connection,
            [("orbit_legacy_key", accountCode)],
            ct,
            softcatAcctCode: accountCode);

        if (!resolvedAccountId.HasValue)
        {
            return (null, null, null, false, true);
        }

        var totalDevices = GetInt(root, "totalDevices") ?? 0;
        var activeDevices = GetInt(root, "activeDevices") ?? 0;
        var staleDevices = GetInt(root, "staleDevices") ?? 0;

        var check = new OrbitPlatformCheck
        {
            Id = Guid.NewGuid(),
            AccountId = resolvedAccountId.Value,
            ConnectionId = connection.Id,
            SourcePlatform = "Aternity",
            Status = staleDevices > 0 ? "Warning" : "Healthy",
            CheckedAt = now,
            StaleDeviceCount = staleDevices,
            QuarantineCount = 0,
            SummaryJson = rawPayloadJson,
            DetailJson = rawPayloadJson
        };
        orbit.PlatformChecks.Add(check);

        var metricDate = DateOnly.FromDateTime((sourceUpdatedAt ?? now).UtcDateTime);
        await UpsertDailyMetricAsync(
            orbit,
            resolvedAccountId.Value,
            connection.Id,
            metricDate,
            "Aternity",
            totalDevices,
            activeDevices,
            staleDevices,
            breakdownJson: rawPayloadJson,
            ct);

        await EmitSignalsFromPayloadAsync(orbit, resolvedAccountId.Value, check.Id, root, now);

        return (resolvedAccountId.Value, "orbit.platform_checks", check.Id, true, false);
    }

    private async Task<(Guid? AccountId, string? CanonicalEntityTable, Guid? CanonicalEntityId, bool Projected, bool UnmappedAccount)> ProjectFlexeraInventoryAsync(
        PlatformDbContext db,
        OrbitDbContext orbit,
        SharedPlatformConnection connection,
        string externalId,
        string rawPayloadJson,
        JsonElement root,
        DateTimeOffset? sourceUpdatedAt,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var orgId = GetString(root, "orgId", "id") ?? externalId;
        var orgName = GetString(root, "orgName", "name");

        var resolvedAccountId = await ResolveAccountIdAsync(
            db,
            connection,
            [("flexera_customer_id", orgId)],
            ct);

        await UpsertAccountIdentifierAsync(
            db,
            resolvedAccountId,
            "flexera_customer_id",
            orgId,
            orgName,
            connection.TenantOrSiteKey,
            isPrimary: true,
            now,
            ct);

        if (!resolvedAccountId.HasValue)
        {
            return (null, null, null, false, true);
        }

        var deviceCount = GetInt(root, "deviceCount", "totalDevices") ?? 0;
        var activeCount = GetInt(root, "activeCount", "activeDevices") ?? 0;
        var breakdown = GetRawJsonOrDefault(root, "summary", rawPayloadJson);
        var metricDate = DateOnly.FromDateTime((sourceUpdatedAt ?? now).UtcDateTime);

        var metric = await UpsertDailyMetricAsync(
            orbit,
            resolvedAccountId.Value,
            connection.Id,
            metricDate,
            "FlexeraOne",
            deviceCount,
            activeCount,
            staleDevices: 0,
            breakdownJson: breakdown,
            ct);

        return (resolvedAccountId.Value, "orbit.account_metrics_daily", metric.Id, true, false);
    }

    private static async Task<OrbitAccountMetricDaily> UpsertDailyMetricAsync(
        OrbitDbContext orbit,
        Guid accountId,
        Guid connectionId,
        DateOnly metricDate,
        string sourcePlatform,
        int totalDevices,
        int activeDevices,
        int staleDevices,
        string breakdownJson,
        CancellationToken ct)
    {
        var metric = orbit.AccountMetricsDaily.Local.FirstOrDefault(m =>
                m.AccountId == accountId &&
                m.MetricDate == metricDate &&
                string.Equals(m.SourcePlatform, sourcePlatform, StringComparison.OrdinalIgnoreCase))
            ?? await orbit.AccountMetricsDaily.FirstOrDefaultAsync(
                m => m.AccountId == accountId &&
                     m.MetricDate == metricDate &&
                     m.SourcePlatform == sourcePlatform,
                ct);

        if (metric is null)
        {
            metric = new OrbitAccountMetricDaily
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                ConnectionId = connectionId,
                MetricDate = metricDate,
                SourcePlatform = sourcePlatform,
                TotalDeviceCount = totalDevices,
                ActiveDeviceCount = activeDevices,
                StaleDeviceCount = staleDevices,
                BreakdownJson = breakdownJson
            };
            orbit.AccountMetricsDaily.Add(metric);
        }
        else
        {
            metric.ConnectionId = connectionId;
            metric.TotalDeviceCount = totalDevices;
            metric.ActiveDeviceCount = activeDevices;
            metric.StaleDeviceCount = staleDevices;
            metric.BreakdownJson = breakdownJson;
        }

        return metric;
    }

    private static async Task EmitSignalsFromPayloadAsync(
        OrbitDbContext orbit,
        Guid accountId,
        Guid platformCheckId,
        JsonElement root,
        DateTimeOffset now)
    {
        if (!TryGetPropertyIgnoreCase(root, "signals", out var signalsEl) || signalsEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in signalsEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;

            var signalKey = GetString(item, "signalKey", "key") ?? "connector.signal";
            var title = GetString(item, "title", "message") ?? signalKey;
            var severity = NormalizeSignalSeverity(GetString(item, "severity"));
            var action = GetString(item, "recommendedAction");

            orbit.Signals.Add(new OrbitSignal
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                PlatformCheckId = platformCheckId,
                SignalKey = signalKey,
                Severity = severity,
                Status = "Open",
                Title = title,
                RecommendedAction = action,
                PayloadJson = item.GetRawText(),
                DetectedAt = now
            });
        }

        await Task.CompletedTask;
    }

    private async Task<SharedAccountIdentifier> UpsertAccountIdentifierAsync(
        PlatformDbContext db,
        Guid? accountId,
        string identifierType,
        string identifierValue,
        string? externalName,
        string? siteScope,
        bool isPrimary,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var existing = db.AccountIdentifiers.Local.FirstOrDefault(i =>
                i.IdentifierType == identifierType && i.IdentifierValue == identifierValue)
            ?? await db.AccountIdentifiers.FirstOrDefaultAsync(
                i => i.IdentifierType == identifierType && i.IdentifierValue == identifierValue,
                ct);

        var isNew = existing is null;
        var entity = existing ?? new SharedAccountIdentifier
        {
            Id = Guid.NewGuid(),
            IdentifierType = identifierType,
            IdentifierValue = identifierValue,
            FirstSeenAt = now,
            CreatedAt = now
        };

        if (accountId.HasValue)
        {
            entity.AccountId = accountId.Value;
            entity.MappingStatus = "Mapped";
        }
        else if (isNew)
        {
            entity.MappingStatus = "Pending";
        }

        if (!string.IsNullOrWhiteSpace(externalName)) entity.ExternalName = externalName;
        if (!string.IsNullOrWhiteSpace(siteScope)) entity.SiteScope = siteScope;
        entity.IsPrimary = entity.IsPrimary || isPrimary;
        entity.LastSeenAt = now;
        entity.UpdatedAt = now;
        entity.ArchivedAt = null;

        if (isNew)
        {
            db.AccountIdentifiers.Add(entity);
        }

        AddAuditLog(
            db,
            isNew ? "AccountIdentifierCreatedFromConnector" : "AccountIdentifierUpdatedFromConnector",
            "account_identifiers",
            entity.Id,
            new
            {
                accountId = entity.AccountId,
                identifierType,
                identifierValue,
                mappingStatus = entity.MappingStatus
            },
            now);

        return entity;
    }

    private static async Task<Guid?> ResolveAccountIdAsync(
        PlatformDbContext db,
        SharedPlatformConnection connection,
        IReadOnlyList<(string IdentifierType, string? IdentifierValue)> candidates,
        CancellationToken ct,
        string? softcatAcctCode = null)
    {
        foreach (var (idType, idVal) in candidates)
        {
            if (string.IsNullOrWhiteSpace(idVal)) continue;
            var trimmed = idVal.Trim();

            var local = db.AccountIdentifiers.Local.FirstOrDefault(i =>
                i.ArchivedAt == null &&
                i.AccountId != null &&
                i.IdentifierType == idType &&
                string.Equals(i.IdentifierValue, trimmed, StringComparison.OrdinalIgnoreCase));
            if (local?.AccountId is Guid localId)
            {
                return localId;
            }

            var fromDb = await db.AccountIdentifiers.AsNoTracking()
                .Where(i => i.ArchivedAt == null &&
                            i.AccountId != null &&
                            i.IdentifierType == idType &&
                            i.IdentifierValue == trimmed)
                .Select(i => i.AccountId)
                .FirstOrDefaultAsync(ct);

            if (fromDb.HasValue)
            {
                return fromDb.Value;
            }

            if (idType == "servicenow_account_id")
            {
                var acctId = db.Accounts.Local.FirstOrDefault(a => a.ServicenowAccountId == trimmed)?.Id
                    ?? await db.Accounts.AsNoTracking()
                        .Where(a => a.ServicenowAccountId == trimmed)
                        .Select(a => (Guid?)a.Id)
                        .FirstOrDefaultAsync(ct);
                if (acctId.HasValue) return acctId.Value;
            }
        }

        if (!string.IsNullOrWhiteSpace(softcatAcctCode))
        {
            var code = softcatAcctCode.Trim();
            var byCode = db.Accounts.Local.FirstOrDefault(a =>
                    string.Equals(a.SoftcatAcctCode, code, StringComparison.OrdinalIgnoreCase))?.Id
                ?? await db.Accounts.AsNoTracking()
                    .Where(a => a.SoftcatAcctCode != null && a.SoftcatAcctCode.ToLower() == code.ToLower())
                    .Select(a => (Guid?)a.Id)
                    .FirstOrDefaultAsync(ct);
            if (byCode.HasValue) return byCode.Value;
        }

        return connection.AccountId;
    }

    public static string ComputeSha256Hex(string payload)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string NormalizeJsonPayload(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return JsonSerializer.Serialize(new { raw }, JsonOptions);
        }
    }

    private static void AddAuditLog(
        PlatformDbContext db,
        string action,
        string entityTable,
        Guid? entityId,
        object diff,
        DateTimeOffset occurredAt)
    {
        var diffJson = SecretScrubber.Scrub(JsonSerializer.Serialize(diff, JsonOptions));
        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = null,
            SourceApp = "automation",
            Action = action,
            EntitySchema = "shared",
            EntityTable = entityTable,
            EntityId = entityId,
            DiffJson = diffJson,
            OccurredAt = occurredAt
        });
    }

    private static string NormalizeSignalSeverity(string? raw)
    {
        return raw?.Trim().ToLowerInvariant() switch
        {
            "green" => "Green",
            "red" => "Red",
            _ => "Amber"
        };
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string? GetString(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.String)
            {
                var s = prop.GetString();
                if (!string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
            else if (prop.ValueKind == JsonValueKind.Number)
            {
                return prop.GetRawText();
            }
            else if (prop.ValueKind == JsonValueKind.Object)
            {
                if (TryGetPropertyIgnoreCase(prop, "value", out var valProp) && valProp.ValueKind == JsonValueKind.String)
                {
                    var v = valProp.GetString();
                    if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
                }
                if (TryGetPropertyIgnoreCase(prop, "display_value", out var dispProp) && dispProp.ValueKind == JsonValueKind.String)
                {
                    var d = dispProp.GetString();
                    if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
                }
            }
        }
        return null;
    }

    private static int? GetInt(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var iv)) return iv;
            if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return null;
    }

    private static decimal? GetDecimal(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var dv)) return dv;
            if (prop.ValueKind == JsonValueKind.String && decimal.TryParse(prop.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return null;
    }

    // ServiceNow priority "1".."4" (or a label such as "2 - High") becomes SAMSync's P1..P4
    internal static string? MapServiceNowPriority(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.Length >= 2 && (trimmed[0] == 'P' || trimmed[0] == 'p') && char.IsDigit(trimmed[1])) return "P" + trimmed[1];
        return char.IsDigit(trimmed[0]) ? "P" + trimmed[0] : trimmed;
    }

    // ServiceNow CSM state labels become SAMSync's case states (Open, Awaiting Customer, Resolved, Closed)
    internal static string? MapServiceNowCaseState(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        var l = label.Trim();
        if (l.Contains("resolved", StringComparison.OrdinalIgnoreCase)) return "Resolved";
        if (l.Contains("closed", StringComparison.OrdinalIgnoreCase) || l.Contains("cancel", StringComparison.OrdinalIgnoreCase)) return "Closed";
        if (l.Contains("awaiting", StringComparison.OrdinalIgnoreCase)) return "Awaiting Customer";
        if (l.Equals("new", StringComparison.OrdinalIgnoreCase) || l.Equals("open", StringComparison.OrdinalIgnoreCase)) return "Open";
        return l;
    }

    // The label ServiceNow shows for a field (sysparm_display_value=all), falling back to its raw value
    private static string? GetDisplayString(JsonElement obj, string name)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out var prop) && prop.ValueKind == JsonValueKind.Object &&
            TryGetPropertyIgnoreCase(prop, "display_value", out var disp) && disp.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(disp.GetString()))
        {
            return disp.GetString()!.Trim();
        }
        return GetString(obj, name);
    }

    private static bool? GetBool(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGetPropertyIgnoreCase(obj, name, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.True) return true;
            if (prop.ValueKind == JsonValueKind.False) return false;
            if (prop.ValueKind is JsonValueKind.String or JsonValueKind.Object)
            {
                var s = prop.ValueKind == JsonValueKind.String ? prop.GetString()?.Trim() : GetString(obj, name);
                if (bool.TryParse(s, out var b)) return b;
                if (s == "1") return true;
                if (s == "0") return false;
            }
        }
        return null;
    }

    private static DateTimeOffset? GetDateTimeOffset(JsonElement obj, params string[] names)
    {
        var raw = GetString(obj, names);
        if (string.IsNullOrWhiteSpace(raw)) return null;

        if (DateTimeOffset.TryParseExact(
            raw,
            "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var snowDto))
        {
            return snowDto;
        }

        if (DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var dto))
        {
            return dto;
        }

        return null;
    }

    private static string GetRawJsonOrDefault(JsonElement obj, string name, string fallback)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out var prop) &&
            prop.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
        {
            return prop.GetRawText();
        }
        return fallback;
    }
}
