using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// ServiceNow account mappings (shared.account_identifiers) and their account numbers.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default)
    {
        // Only ServiceNow accounts: the table also holds other platforms' IDs (such as Snow Atlas tenants), which they need
        // to link their data. One row per account: the sync also keeps the account number (servicenow_acct_number) as a
        // second identifier, so that's hidden and the number shown on the sys_id row instead, as that's what people can check.
        var mappings = await db.AccountIdentifiers.AsNoTracking()
            .Where(m => m.ArchivedAt == null && m.IdentifierType == ServiceNowAccountIdType)
            .ToListAsync(ct);
        var accountIds = mappings.Where(m => m.AccountId != null).Select(m => m.AccountId!.Value).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var numbers = await GetServiceNowAccountNumbersAsync(
            mappings.Select(m => m.IdentifierValue).ToList(), ct);

        return mappings.Select(m => new ServiceNowAccountMapping
        {
            Id = m.Id.ToString(),
            ServiceNowAccountName = m.ExternalName ?? m.IdentifierValue,
            ServiceNowId = numbers.GetValueOrDefault(m.IdentifierValue, m.IdentifierValue),
            MappedAccountId = m.AccountId?.ToString(),
            MappedAccountName = m.AccountId is Guid aid && accounts.TryGetValue(aid, out var an) ? an : null,
            Status = m.MappingStatus,
            FirstSeen = m.FirstSeenAt.ToString("yyyy-MM-dd"),
            LastSeen = m.LastSeenAt.ToString("yyyy-MM-dd")
        }).ToList();
    }

    private const string ServiceNowAccountIdType = "servicenow_account_id";
    private const string ServiceNowAcctNumberType = "servicenow_acct_number";

    /// <summary>ServiceNow account numbers (ACCT...) by sys_id, from the stored ServiceNow account records.</summary>
    private async Task<Dictionary<string, string>> GetServiceNowAccountNumbersAsync(IReadOnlyCollection<string> sysIds, CancellationToken ct)
    {
        var numbers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (sysIds.Count == 0) return numbers;
        var records = await (from r in db.ConnectorRecords.AsNoTracking()
                             join c in db.PlatformConnections.AsNoTracking() on r.ConnectionId equals c.Id
                             where c.PlatformType == "ServiceNow" && r.DatasetKey == "accounts" && sysIds.Contains(r.ExternalId)
                             select new { r.ExternalId, r.PayloadJson }).ToListAsync(ct);
        foreach (var r in records)
        {
            using var doc = JsonDocument.Parse(r.PayloadJson);
            // Polled with sysparm_display_value=all, so a field may be {"value","display_value"}.
            if (!doc.RootElement.TryGetProperty("number", out var n)) continue;
            if (n.ValueKind == JsonValueKind.Object && n.TryGetProperty("value", out var v)) n = v;
            if (n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString())) numbers[r.ExternalId] = n.GetString()!.Trim();
        }
        return numbers;
    }

    public async Task<ServiceNowAccountMapping> CreateMappingAsync(ServiceNowAccountMapping mapping, string actorEmail, CancellationToken ct = default)
    {
        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var id = Guid.TryParse(mapping.Id, out var parsed) ? parsed : Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        Guid? mappedAccountId = Guid.TryParse(mapping.MappedAccountId, out var aid) ? aid : null;
        SharedAccount? account = mappedAccountId.HasValue
            ? await db.Accounts.FirstOrDefaultAsync(a => a.Id == mappedAccountId.Value && a.ArchivedAt == null, ct)
            : null;

        var status = account is not null
            ? "Mapped"
            : (string.Equals(mapping.Status, "Ignored", StringComparison.OrdinalIgnoreCase) ? "Ignored" : "Pending");

        var entity = new SharedAccountIdentifier
        {
            Id = id,
            AccountId = account?.Id,
            IdentifierType = "servicenow_account_id",
            IdentifierValue = mapping.ServiceNowId.Trim(),
            ExternalName = string.IsNullOrWhiteSpace(mapping.ServiceNowAccountName) ? null : mapping.ServiceNowAccountName.Trim(),
            MappingStatus = status,
            FirstSeenAt = now,
            LastSeenAt = now,
            CreatedAt = now,
            CreatedByUserId = actor?.Id,
            UpdatedAt = now,
            UpdatedByUserId = actor?.Id
        };

        if (account is not null && string.IsNullOrWhiteSpace(account.ServicenowAccountId))
        {
            account.ServicenowAccountId = entity.IdentifierValue;
            account.UpdatedAt = now;
            account.UpdatedByUserId = actor?.Id;
        }

        db.AccountIdentifiers.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "MappingCreated", "shared", "account_identifiers", id, new { entity.IdentifierValue, entity.MappingStatus }, now);
        await db.SaveChangesAsync(ct);

        mapping.Id = id.ToString();
        mapping.MappedAccountId = account?.Id.ToString();
        mapping.MappedAccountName = account?.Name;
        mapping.Status = status;
        mapping.FirstSeen = now.ToString("yyyy-MM-dd");
        mapping.LastSeen = now.ToString("yyyy-MM-dd");
        return mapping;
    }

    public async Task<ServiceNowAccountMapping?> UpdateMappingAsync(string id, ServiceNowAccountMapping updated, string actorEmail, CancellationToken ct = default)
    {
        // All or nothing: a new customer is never left behind without its mapping
        ServiceNowAccountMapping? saved = null;
        await InTransactionAsync(async () => (saved = await SaveMappingAsync(id, updated, actorEmail, ct)) is not null, ct);
        return saved;
    }

    private async Task<ServiceNowAccountMapping?> SaveMappingAsync(string id, ServiceNowAccountMapping updated, string actorEmail, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var mapId)) return null;
        var entity = await db.AccountIdentifiers.FirstOrDefaultAsync(m => m.Id == mapId && m.ArchivedAt == null, ct);
        if (entity is null) return null;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;

        // ServiceNowId is only displayed (for ServiceNow it's the account number, not the sys_id this row is keyed on), so it's never saved.
        if (!string.IsNullOrWhiteSpace(updated.ServiceNowAccountName))
            entity.ExternalName = updated.ServiceNowAccountName.Trim();

        SharedAccount? account = null;
        if (updated.CreateAccount && entity.AccountId is null)
        {
            account = new SharedAccount
            {
                Id = Guid.NewGuid(),
                Name = entity.ExternalName ?? entity.IdentifierValue,
                ServicenowAccountId = entity.IdentifierType == ServiceNowAccountIdType ? entity.IdentifierValue : null,
                IsActive = true,
                CreatedAt = now,
                CreatedByUserId = actor?.Id,
                UpdatedAt = now,
                UpdatedByUserId = actor?.Id
            };
            db.Accounts.Add(account);
            AddAuditLog(actor?.Id, actorEmail, "AccountCreatedFromMapping", "shared", "accounts", account.Id, new { account.Name, entity.IdentifierValue }, now);
            // Save the customer first: the model has no relationships, so EF could otherwise write the mapping before it.
            await db.SaveChangesAsync(ct);
        }
        else if (Guid.TryParse(updated.MappedAccountId, out var aid))
        {
            account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == aid && a.ArchivedAt == null, ct);
        }

        if (account is not null)
        {
            entity.AccountId = account.Id;
            entity.MappingStatus = "Mapped";
            if (string.IsNullOrWhiteSpace(account.ServicenowAccountId))
            {
                account.ServicenowAccountId = entity.IdentifierValue;
                account.UpdatedAt = now;
                account.UpdatedByUserId = actor?.Id;
            }
        }
        else if (string.Equals(updated.Status, "Ignored", StringComparison.OrdinalIgnoreCase))
        {
            entity.AccountId = null;
            entity.MappingStatus = "Ignored";
        }
        else
        {
            entity.AccountId = null;
            entity.MappingStatus = "Pending";
        }

        entity.LastSeenAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;

        string? acctNumber = null;
        if (entity.IdentifierType == ServiceNowAccountIdType)
        {
            // The hidden account-number identifier follows this row, so the two never point at different customers.
            (await GetServiceNowAccountNumbersAsync([entity.IdentifierValue], ct)).TryGetValue(entity.IdentifierValue, out acctNumber);
            if (acctNumber is not null)
            {
                var aliases = await db.AccountIdentifiers
                    .Where(i => i.IdentifierType == ServiceNowAcctNumberType && i.IdentifierValue == acctNumber && i.ArchivedAt == null)
                    .ToListAsync(ct);
                foreach (var alias in aliases)
                {
                    alias.AccountId = entity.AccountId;
                    alias.MappingStatus = entity.MappingStatus;
                    alias.UpdatedAt = now;
                    alias.UpdatedByUserId = actor?.Id;
                }
            }
        }

        AddAuditLog(actor?.Id, actorEmail, "MappingUpdated", "shared", "account_identifiers", entity.Id, new { entity.IdentifierValue, entity.MappingStatus, entity.AccountId }, now);
        if (account is not null && entity.IdentifierType.StartsWith("servicenow_", StringComparison.Ordinal))
        {
            // Make the ServiceNow sync due now, so this customer's cases and contacts link up within minutes, not the hour.
            var datasets = await (from d in db.ConnectionDatasets
                                  join c in db.PlatformConnections on d.ConnectionId equals c.Id
                                  where c.PlatformType == "ServiceNow"
                                  select d).ToListAsync(ct);
            foreach (var d in datasets) d.LastPolledAt = null;
        }
        await db.SaveChangesAsync(ct);

        return new ServiceNowAccountMapping
        {
            Id = entity.Id.ToString(),
            ServiceNowAccountName = entity.ExternalName ?? entity.IdentifierValue,
            ServiceNowId = acctNumber ?? entity.IdentifierValue,
            MappedAccountId = entity.AccountId?.ToString(),
            MappedAccountName = account?.Name,
            Status = entity.MappingStatus,
            FirstSeen = entity.FirstSeenAt.ToString("yyyy-MM-dd"),
            LastSeen = entity.LastSeenAt.ToString("yyyy-MM-dd")
        };
    }

    public async Task<bool> DeleteMappingAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var mapId)) return false;
        var entity = await db.AccountIdentifiers.FirstOrDefaultAsync(m => m.Id == mapId && m.ArchivedAt == null, ct);
        if (entity is null) return false;

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        entity.ArchivedAt = now;
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actor?.Id;
        AddAuditLog(actor?.Id, actorEmail, "MappingDeleted", "shared", "account_identifiers", entity.Id, new { entity.IdentifierValue }, now);

        await db.SaveChangesAsync(ct);
        return true;
    }
}
