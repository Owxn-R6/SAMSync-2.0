using Microsoft.EntityFrameworkCore;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Data;

// Products held by accounts, and the shared product catalogue they point at.
public sealed partial class PostgresSamSyncRepository
{
    public async Task<IReadOnlyList<AccountProduct>> GetAccountProductsAsync(CancellationToken ct = default)
    {
        var rows = await db.AccountProducts.AsNoTracking().Where(p => p.ArchivedAt == null).ToListAsync(ct);
        var productIds = rows.Select(r => r.ProductId).Distinct().ToList();
        var products = await refDb.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var accountIds = rows.Select(r => r.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        var rowIds = rows.Select(r => r.Id).ToList();
        var renewalLinks = await db.RenewalProducts.AsNoTracking().Where(l => rowIds.Contains(l.AccountProductId)).ToListAsync(ct);
        var renewalByProduct = renewalLinks
            .GroupBy(r => r.AccountProductId)
            .ToDictionary(g => g.Key, g => g.First().RenewalId);

        return rows
            .Select(r => ToAccountProductDto(r, products.GetValueOrDefault(r.ProductId),
                accounts.GetValueOrDefault(r.AccountId), renewalByProduct.TryGetValue(r.Id, out var ren) ? ren : null))
            .OrderBy(p => p.AccountName).ThenBy(p => p.ProductName)
            .ToList();
    }

    public async Task<AccountProductMutationResult> CreateAccountProductAsync(AccountProduct product, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(product.AccountId, out var accountId)) return new AccountProductMutationResult(AccountItemMutationStatus.AccountNotFound);
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.ArchivedAt == null, ct);
        if (account is null) return new AccountProductMutationResult(AccountItemMutationStatus.AccountNotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var catalogProduct = await FindOrCreateProductAsync(product, actor?.Id, now, ct);
        var entity = new SharedAccountProduct
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            ProductId = catalogProduct.Id,
            CreatedAt = now,
            CreatedByUserId = actor?.Id
        };
        ApplyAccountProductFields(entity, product, actor?.Id, now);
        db.AccountProducts.Add(entity);
        AddAuditLog(actor?.Id, actorEmail, "AccountProductCreated", "shared", "account_products", entity.Id,
            new { catalogProduct.ProductName, entity.AccountId }, now);
        await db.SaveChangesAsync(ct);
        return new AccountProductMutationResult(AccountItemMutationStatus.Success,
            ToAccountProductDto(entity, catalogProduct, account.Name, null));
    }

    public async Task<AccountProductMutationResult> UpdateAccountProductAsync(string id, AccountProduct updated, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rowId)) return new AccountProductMutationResult(AccountItemMutationStatus.NotFound);
        var entity = await db.AccountProducts.FirstOrDefaultAsync(p => p.Id == rowId && p.ArchivedAt == null, ct);
        if (entity is null) return new AccountProductMutationResult(AccountItemMutationStatus.NotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        var catalogProduct = await FindOrCreateProductAsync(updated, actor?.Id, now, ct);
        entity.ProductId = catalogProduct.Id;
        ApplyAccountProductFields(entity, updated, actor?.Id, now);
        AddAuditLog(actor?.Id, actorEmail, "AccountProductUpdated", "shared", "account_products", entity.Id,
            new { catalogProduct.ProductName, entity.PassedAggregationTest, entity.PassedPortalTest }, now);
        await db.SaveChangesAsync(ct);

        var accountName = await db.Accounts.AsNoTracking().Where(a => a.Id == entity.AccountId).Select(a => a.Name).FirstOrDefaultAsync(ct);
        var renewalId = await db.RenewalProducts.AsNoTracking().Where(r => r.AccountProductId == entity.Id).Select(r => (Guid?)r.RenewalId).FirstOrDefaultAsync(ct);
        return new AccountProductMutationResult(AccountItemMutationStatus.Success,
            ToAccountProductDto(entity, catalogProduct, accountName, renewalId));
    }

    public async Task<AccountProductMutationResult> EndAccountProductAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rowId)) return new AccountProductMutationResult(AccountItemMutationStatus.NotFound);
        var entity = await db.AccountProducts.FirstOrDefaultAsync(p => p.Id == rowId && p.ArchivedAt == null, ct);
        if (entity is null) return new AccountProductMutationResult(AccountItemMutationStatus.NotFound);

        var actor = await FindUserByEmailAsync(actorEmail, ct);
        var now = DateTimeOffset.UtcNow;
        (entity.EndedAt, entity.UpdatedAt, entity.UpdatedByUserId) = (now, now, actor?.Id);
        AddAuditLog(actor?.Id, actorEmail, "AccountProductEnded", "shared", "account_products", entity.Id, new { entity.AccountId }, now);
        await db.SaveChangesAsync(ct);
        return new AccountProductMutationResult(AccountItemMutationStatus.Success,
            (await GetAccountProductsAsync(ct)).First(p => p.Id == id));
    }

    /// <summary>
    /// Products are a shared catalogue keyed by name (uq_products_product_name). An existing
    /// product is reused as it is; a new name adds a catalogue entry with the set and vendor given.
    /// </summary>
    private async Task<SharedProduct> FindOrCreateProductAsync(AccountProduct src, Guid? actorId, DateTimeOffset now, CancellationToken ct)
    {
        var name = src.ProductName.Trim();
        var catalog = refDb;
        var existing = catalog.Products.Local.FirstOrDefault(p => p.ProductName == name)
            ?? await catalog.Products.FirstOrDefaultAsync(p => p.ProductName == name, ct);
        if (existing is not null) return existing;

        var set = string.IsNullOrWhiteSpace(src.ProductSet) ? "Other" : src.ProductSet.Trim();
        var created = new SharedProduct
        {
            Id = Guid.NewGuid(),
            ProductName = name,
            ProductSet = set,
            ProductVendor = string.IsNullOrWhiteSpace(src.ProductVendor) ? "Other" : src.ProductVendor.Trim(),
            IsConnector = set.Contains("Connector", StringComparison.OrdinalIgnoreCase),
            CreatedAt = now,
            CreatedByUserId = actorId,
            UpdatedAt = now,
            UpdatedByUserId = actorId
        };
        catalog.Products.Add(created);
        // The model maps no relationship between products and account_products, so EF can't order
        // the inserts itself. Save the catalogue row first or Postgres rejects the account product
        // with account_products_product_id_fkey.
        await catalog.SaveChangesAsync(ct);
        await db.MirrorReferenceIfDemoAsync(catalog, ct);
        return created;
    }

    private static void ApplyAccountProductFields(SharedAccountProduct entity, AccountProduct src, Guid? actorId, DateTimeOffset now)
    {
        entity.OrderRef = NullIfBlank(src.OrderReference);
        entity.Schedule = NullIfBlank(src.Schedule);
        entity.PassedAggregationTest = src.PassedAggregationTest;
        entity.PassedPortalTest = src.PassedPortalTest;
        entity.TestingNote = NullIfBlank(src.TestingNote);
        entity.UpdatedAt = now;
        entity.UpdatedByUserId = actorId;
    }

    private static AccountProduct ToAccountProductDto(SharedAccountProduct r, SharedProduct? p, string? accountName, Guid? renewalId) => new()
    {
        Id = r.Id.ToString(),
        AccountId = r.AccountId.ToString(),
        AccountName = accountName ?? string.Empty,
        ProductName = p?.ProductName ?? string.Empty,
        ProductSet = p?.ProductSet ?? string.Empty,
        ProductVendor = p?.ProductVendor ?? string.Empty,
        OrderReference = r.OrderRef ?? string.Empty,
        Schedule = r.Schedule ?? string.Empty,
        RenewalId = renewalId?.ToString(),
        PassedAggregationTest = r.PassedAggregationTest,
        PassedPortalTest = r.PassedPortalTest,
        TestingNote = r.TestingNote ?? string.Empty,
        Source = r.Source,
        EndedAt = r.EndedAt?.ToString("o")
    };
}
