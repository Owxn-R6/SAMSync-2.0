using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData;
using System.Security.Cryptography;
using SamSync.Api.Auth;
using SamSync.Api.Models;

namespace SamSync.Api.Data;

public sealed class InMemorySamSyncRepository(InMemoryStore store) : ISamSyncRepository
{
    private NotificationPreferencesDto _preferences = new();
    private readonly List<NotificationDto> _notifications =
    [
        new()
        {
            Id = "ntf-001",
            SourceApp = "samsync",
            EventType = "samsync.consultancy.task_overdue",
            Title = "Local Demo Mode Active",
            Message = "Configure ConnectionStrings__Default to connect to Azure PostgreSQL.",
            DeepLinkUrl = "/",
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow.ToString("O")
        }
    ];

    public Task<(string DataMode, bool DbConnected)> GetHealthAsync(CancellationToken ct = default)
        => Task.FromResult(("InMemory", false));

    public Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Account>>(store.Accounts);

    public Task<Account> CreateAccountAsync(Account account, string actorEmail, CancellationToken ct = default)
    {
        account.Id = string.IsNullOrWhiteSpace(account.Id) ? $"acc-{Guid.NewGuid():N}"[..12] : account.Id;
        store.Accounts.Insert(0, account);
        ApplyHotChange(account, actorEmail);
        return Task.FromResult(account);
    }

    public Task<Account?> UpdateAccountAsync(string id, Account updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Accounts.FindIndex(a => a.Id == id);
        if (idx < 0) return Task.FromResult<Account?>(null);
        updated.Id = id;
        // Retirement only changes through SetAccountRetiredAsync, never through a save.
        var current = store.Accounts[idx];
        updated.IsRetired = current.IsRetired;
        updated.RetiredAt = current.RetiredAt;
        updated.RetiredBy = current.RetiredBy;
        updated.RetiredReason = current.RetiredReason;
        updated.CjtContact = current.CjtContact;
        updated.AccountManagerSetLocallyAt = (current.AccountManager ?? string.Empty).Trim() != (updated.AccountManager ?? string.Empty).Trim()
            ? DateTimeOffset.UtcNow.ToString("o") : current.AccountManagerSetLocallyAt;
        ApplyHotChange(updated, actorEmail);
        store.Accounts[idx] = updated;
        return Task.FromResult<Account?>(updated);
    }

    /// <summary>Same rules as PostgresSamSyncRepository.ApplyHotChangeAsync, kept in memory.</summary>
    private void ApplyHotChange(Account account, string actorEmail)
    {
        var now = DateTimeOffset.UtcNow;
        var open = store.HotPeriods.FirstOrDefault(p => p.AccountId == account.Id && p.EndedAt is null);
        var since = HotCustomerRules.ParseSince(account.HotSince);
        var reason = string.IsNullOrWhiteSpace(account.HotReason) ? null : account.HotReason.Trim();
        var resolution = string.IsNullOrWhiteSpace(account.HotResolution) ? null : account.HotResolution.Trim();
        account.HotResolution = null;
        if (account.IsHotCustomer)
        {
            if (open is null)
            {
                open = new HotCustomerPeriod
                {
                    Id = Guid.NewGuid().ToString(), AccountId = account.Id, AccountName = account.Name, Reason = reason,
                    StartedAt = HotCustomerRules.Iso(since ?? now), LevelAtStart = account.HotEscalationLevel, StartedBy = actorEmail
                };
                store.HotPeriods.Insert(0, open);
            }
            else
            {
                if (HotCustomerRules.SinceChanged(HotCustomerRules.ParseSince(open.StartedAt), since)) open.StartedAt = HotCustomerRules.Iso(since);
                if (reason is not null) open.Reason = reason;
            }
            account.HotSince = open.StartedAt;
            account.HotReason = open.Reason;
            return;
        }
        if (open is not null)
        {
            open.EndedAt = HotCustomerRules.Iso(now);
            open.EndedBy = actorEmail;
            open.Resolution = resolution;
        }
        account.HotSince = null;
        account.HotReason = null;
    }

    public Task<IReadOnlyList<HotCustomerPeriod>> GetHotHistoryAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var p in store.HotPeriods)
        {
            p.DurationDays = HotCustomerRules.DurationDays(HotCustomerRules.ParseSince(p.StartedAt), HotCustomerRules.ParseSince(p.EndedAt), now);
        }
        return Task.FromResult<IReadOnlyList<HotCustomerPeriod>>(store.HotPeriods.ToList());
    }

    public Task<Account?> SetAccountRetiredAsync(string id, bool retired, string? reason, string actorEmail, CancellationToken ct = default)
    {
        var account = store.Accounts.FirstOrDefault(a => a.Id == id);
        if (account is null) return Task.FromResult<Account?>(null);
        if (retired && !account.IsRetired)
        {
            account.IsRetired = true;
            account.RetiredAt = DateTimeOffset.UtcNow.ToString("o");
            account.RetiredBy = actorEmail;
            account.RetiredReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        }
        else if (!retired && account.IsRetired)
        {
            account.IsRetired = false;
            account.RetiredAt = null;
            account.RetiredBy = null;
            account.RetiredReason = null;
        }
        return Task.FromResult<Account?>(account);
    }

    // Without the database there's no ORBIT to read, unless a test has put rows in the store
    public Task<OrbitIndicators?> GetOrbitIndicatorsAsync(string accountId, CancellationToken ct = default)
    {
        Account? account;
        lock (store.Accounts) account = store.Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null) return Task.FromResult<OrbitIndicators?>(null);
        if (store.OrbitIndicatorRows is not { } rows) return Task.FromResult<OrbitIndicators?>(new OrbitIndicators { Status = OrbitIndicatorReader.Unavailable });
        return Task.FromResult<OrbitIndicators?>(OrbitIndicatorReader.Map(OrbitIndicatorReader.ByName(rows)(account.Name), store.OrbitScoreHistory.GetValueOrDefault(account.Name)));
    }

    public Task<IReadOnlyList<OrbitIndicatorRow>> GetOrbitIndicatorRowsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OrbitIndicatorRow>>(store.OrbitIndicatorRows ?? []);

    // No settings table without the database, so callers use their defaults.
    public Task<string?> GetAppSettingAsync(string key, CancellationToken ct = default) => Task.FromResult<string?>(null);

    public Task<SnowAtlasSummary?> GetSnowAtlasAsync(string accountId, CancellationToken ct = default)
    {
        Account? account;
        lock (store.Accounts) account = store.Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null) return Task.FromResult<SnowAtlasSummary?>(null);
        if (store.SnowAtlas is not { } all) return Task.FromResult<SnowAtlasSummary?>(new SnowAtlasSummary { Status = SnowAtlasReader.Unavailable });
        if (!all.TryGetValue(accountId, out var mine)) return Task.FromResult<SnowAtlasSummary?>(SnowAtlasReader.Build([], null));
        var latest = mine.Checks.Where(c => c.SourcePlatform == "SnowAtlas").OrderByDescending(c => c.CheckedAt).FirstOrDefault();
        return Task.FromResult<SnowAtlasSummary?>(SnowAtlasReader.Build(mine.Connections, latest));
    }

    public Task<IReadOnlyList<AccountFieldListItem>> GetFieldListAsync(string category, CancellationToken ct = default)
    {
        lock (store.FieldLists)
        {
            var list = store.FieldLists.GetValueOrDefault(category) ?? [];
            return Task.FromResult<IReadOnlyList<AccountFieldListItem>>(list.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }
    }

    public Task<AccountFieldListItem> AddFieldListItemAsync(string category, string name, string actorEmail, CancellationToken ct = default)
    {
        lock (store.FieldLists)
        {
            if (!store.FieldLists.TryGetValue(category, out var list)) store.FieldLists[category] = list = [];
            var existing = list.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return Task.FromResult(existing);
            var item = new AccountFieldListItem { Id = $"fl-{Guid.NewGuid():N}"[..12], Name = name };
            list.Add(item);
            return Task.FromResult(item);
        }
    }

    public Task<bool> RemoveFieldListItemAsync(string category, string id, string actorEmail, CancellationToken ct = default)
    {
        lock (store.FieldLists)
        {
            return Task.FromResult(store.FieldLists.TryGetValue(category, out var list) && list.RemoveAll(i => i.Id == id) > 0);
        }
    }

    public Task<bool> DeleteAccountAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (store.Accounts.RemoveAll(a => a.Id == id) == 0) return Task.FromResult(false);
        // The account's own contacts, products and renewals go with it, as in the database.
        store.Contacts.RemoveAll(c => c.AccountId == id);
        store.AccountProducts.RemoveAll(p => p.AccountId == id);
        store.Renewals.RemoveAll(r => r.AccountId == id);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<AccountRenewal>> GetRenewalsAsync(string? accountId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AccountRenewal>>(
            string.IsNullOrWhiteSpace(accountId)
                ? store.Renewals
                : store.Renewals.Where(r => r.AccountId == accountId).ToList());

    public Task<AccountRenewal> CreateRenewalAsync(AccountRenewal renewal, string actorEmail, CancellationToken ct = default)
    {
        renewal.Id = string.IsNullOrWhiteSpace(renewal.Id) ? $"ren-{Guid.NewGuid():N}"[..12] : renewal.Id;
        store.Renewals.Insert(0, renewal);
        return Task.FromResult(renewal);
    }

    public Task<AccountRenewal?> UpdateRenewalAsync(string id, AccountRenewal updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Renewals.FindIndex(r => r.Id == id);
        if (idx < 0) return Task.FromResult<AccountRenewal?>(null);
        updated.Id = id;
        store.Renewals[idx] = updated;
        return Task.FromResult<AccountRenewal?>(updated);
    }

    public Task<bool> DeleteRenewalAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Renewals.RemoveAll(r => r.Id == id) > 0);

    public Task<IReadOnlyList<ConsultancyProject>> GetProjectsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ConsultancyProject>>(store.Projects);

    public Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default)
    {
        project.Id = string.IsNullOrWhiteSpace(project.Id) ? $"prj-{Guid.NewGuid():N}"[..12] : project.Id;
        store.Projects.Insert(0, project);
        return Task.FromResult(project);
    }

    public Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Projects.FindIndex(p => p.Id == id);
        if (idx < 0) return Task.FromResult<ConsultancyProject?>(null);
        updated.Id = id;
        store.Projects[idx] = updated;
        return Task.FromResult<ConsultancyProject?>(updated);
    }

    public Task<bool> DeleteProjectAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Projects.RemoveAll(p => p.Id == id) > 0);

    public Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ConsultancyTask>>(store.Tasks);

    public Task<ConsultancyTask> CreateTaskAsync(ConsultancyTask task, string actorEmail, CancellationToken ct = default)
    {
        task.Id = string.IsNullOrWhiteSpace(task.Id) ? $"tsk-{Guid.NewGuid():N}"[..12] : task.Id;
        store.Tasks.Insert(0, task);
        return Task.FromResult(task);
    }

    public Task<ConsultancyTask?> UpdateTaskAsync(string id, ConsultancyTask updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Tasks.FindIndex(t => t.Id == id);
        if (idx < 0) return Task.FromResult<ConsultancyTask?>(null);
        updated.Id = id;
        store.Tasks[idx] = updated;
        return Task.FromResult<ConsultancyTask?>(updated);
    }

    public Task<bool> DeleteTaskAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Tasks.RemoveAll(t => t.Id == id) > 0);

    public Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SamDocument>>(store.Documents);

    public Task<SamDocument> CreateDocumentAsync(SamDocument document, string actorEmail, CancellationToken ct = default)
    {
        document.Id = string.IsNullOrWhiteSpace(document.Id) ? $"doc-{Guid.NewGuid():N}"[..12] : document.Id;
        document.CustomFieldsJson = string.IsNullOrWhiteSpace(document.CustomFieldsJson) ? "{}" : document.CustomFieldsJson;
        document.FrozenSnapshotId = null;
        DocumentContentMapper.NormalizeAliases(document);
        document.Content = DocumentContentMapper.FilterAllowed(document.Content);
        if (!string.IsNullOrWhiteSpace(document.AccountId) && string.IsNullOrWhiteSpace(document.AccountName))
        {
            document.AccountName = store.Accounts.FirstOrDefault(a => a.Id == document.AccountId)?.Name ?? string.Empty;
        }
        if (!string.IsNullOrWhiteSpace(document.ProjectId) && string.IsNullOrWhiteSpace(document.ProjectName))
        {
            document.ProjectName = store.Projects.FirstOrDefault(p => p.Id == document.ProjectId)?.ProjectName ?? string.Empty;
        }
        store.Documents.Insert(0, document);
        return Task.FromResult(document);
    }

    public Task<DocumentUpdateResult> UpdateDocumentAsync(string id, SamDocument updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Documents.FindIndex(d => d.Id == id);
        if (idx < 0) return Task.FromResult(new DocumentUpdateResult(DocumentMutationStatus.NotFound));

        var existing = store.Documents[idx];
        if (existing.FrozenSnapshotId is not null)
        {
            return Task.FromResult(new DocumentUpdateResult(
                DocumentMutationStatus.FrozenConflict,
                null,
                existing.FrozenSnapshotId));
        }

        updated.Id = id;
        updated.TemplateId ??= existing.TemplateId;
        if (string.IsNullOrWhiteSpace(updated.CustomFieldsJson))
        {
            updated.CustomFieldsJson = existing.CustomFieldsJson;
        }
        updated.FrozenSnapshotId = existing.FrozenSnapshotId;
        DocumentContentMapper.NormalizeAliases(updated);
        var content = new Dictionary<string, System.Text.Json.JsonElement>(existing.Content ?? [], StringComparer.Ordinal);
        foreach (var kv in DocumentContentMapper.FilterAllowed(updated.Content) ?? [])
        {
            content[kv.Key] = kv.Value;
        }
        updated.Content = content;
        store.Documents[idx] = updated;
        return Task.FromResult(new DocumentUpdateResult(DocumentMutationStatus.Success, updated));
    }

    public Task<DocumentMutationStatus> DeleteDocumentAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        var existing = store.Documents.FirstOrDefault(d => d.Id == id);
        if (existing is null) return Task.FromResult(DocumentMutationStatus.NotFound);
        if (existing.FrozenSnapshotId is not null) return Task.FromResult(DocumentMutationStatus.FrozenConflict);

        store.Documents.Remove(existing);
        return Task.FromResult(DocumentMutationStatus.Success);
    }

    public Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<MasterServer>>(store.Servers);

    public Task<ServerMutationResult> CreateServerAsync(MasterServer server, string actorEmail, CancellationToken ct = default)
    {
        server.ServerName = server.ServerName.Trim();
        if (store.Servers.Any(s => s.ServerName.Equals(server.ServerName, StringComparison.Ordinal)))
        {
            return Task.FromResult(new ServerMutationResult(ServerMutationStatus.NameTaken));
        }
        if (!string.IsNullOrWhiteSpace(server.AccountId))
        {
            var account = store.Accounts.FirstOrDefault(a => a.Id == server.AccountId);
            if (account is null) return Task.FromResult(new ServerMutationResult(ServerMutationStatus.AccountNotFound));
            server.AccountName = account.Name;
        }
        server.Id = $"srv-{Guid.NewGuid():N}"[..12];
        server.CpuUsagePercent = 0;
        server.RamUsageGb = 0;
        server.Drives = [];
        server.Services = [];
        server.Automations = [];
        store.Servers.Add(server);
        return Task.FromResult(new ServerMutationResult(ServerMutationStatus.Success, server));
    }

    public Task<ServerMutationResult> UpdateServerAsync(string id, MasterServer updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Servers.FindIndex(s => s.Id == id);
        if (idx < 0) return Task.FromResult(new ServerMutationResult(ServerMutationStatus.NotFound));
        var existing = store.Servers[idx];

        var name = updated.ServerName.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = existing.ServerName;
        if (name != existing.ServerName && store.Servers.Any(s => s.Id != id && s.ServerName == name))
        {
            return Task.FromResult(new ServerMutationResult(ServerMutationStatus.NameTaken));
        }

        // Account link and telemetry are not editable from the Servers tab.
        updated.Id = id;
        updated.ServerName = name;
        updated.AccountId = existing.AccountId;
        updated.AccountName = existing.AccountName;
        updated.CpuUsagePercent = existing.CpuUsagePercent;
        updated.RamUsageGb = existing.RamUsageGb;
        updated.Drives = existing.Drives;
        updated.Services = existing.Services;
        updated.Automations = existing.Automations;
        store.Servers[idx] = updated;
        return Task.FromResult(new ServerMutationResult(ServerMutationStatus.Success, updated));
    }

    public Task<IReadOnlyList<AccountContact>> GetContactsAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var c in store.Contacts)
        {
            c.FlagOnHealthcheck = AccountItemValidation.IsFlagged(AccountItemValidation.ParseDate(c.LastActivityDate), now);
            c.ContactRole = string.Empty;
        }
        // Main and Backup by the same rule as the database version. There's no ServiceNow sync here, so the lead is Main
        foreach (var account in store.Contacts.GroupBy(c => c.AccountId))
        {
            var (main, backup) = ContactRoles.Pick(account.Select(c => new ContactRoles.Person(c.Id, c.FullName, c.IsLeadContact, c.ServiceNowId, null)).ToList(), null);
            foreach (var c in account) c.ContactRole = c.Id == main ? ContactRoles.Main : c.Id == backup ? ContactRoles.Backup : string.Empty;
        }
        return Task.FromResult<IReadOnlyList<AccountContact>>(store.Contacts);
    }

    public Task<ContactMutationResult> CreateContactAsync(AccountContact contact, string actorEmail, CancellationToken ct = default)
    {
        if (store.Accounts.All(a => a.Id != contact.AccountId))
            return Task.FromResult(new ContactMutationResult(AccountItemMutationStatus.AccountNotFound));
        contact.Id = $"cnt-{Guid.NewGuid():N}"[..12];
        contact.FullName = contact.FullName.Trim();
        contact.FlagOnHealthcheck = AccountItemValidation.IsFlagged(AccountItemValidation.ParseDate(contact.LastActivityDate), DateTimeOffset.UtcNow);
        if (contact.IsLeadContact) ClearOtherLeads(contact.AccountId, contact.Id);
        store.Contacts.Insert(0, contact);
        return Task.FromResult(new ContactMutationResult(AccountItemMutationStatus.Success, contact));
    }

    public Task<ContactMutationResult> UpdateContactAsync(string id, AccountContact updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Contacts.FindIndex(c => c.Id == id);
        if (idx < 0) return Task.FromResult(new ContactMutationResult(AccountItemMutationStatus.NotFound));
        updated.Id = id;
        updated.AccountId = store.Contacts[idx].AccountId; // a contact can't move between accounts
        updated.FullName = updated.FullName.Trim();
        updated.FlagOnHealthcheck = AccountItemValidation.IsFlagged(AccountItemValidation.ParseDate(updated.LastActivityDate), DateTimeOffset.UtcNow);
        if (updated.IsLeadContact) ClearOtherLeads(updated.AccountId, id);
        store.Contacts[idx] = updated;
        return Task.FromResult(new ContactMutationResult(AccountItemMutationStatus.Success, updated));
    }

    private void ClearOtherLeads(string accountId, string keepId)
    {
        foreach (var c in store.Contacts.Where(c => c.AccountId == accountId && c.Id != keepId)) c.IsLeadContact = false;
    }

    public Task<IReadOnlyList<AccountProduct>> GetAccountProductsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AccountProduct>>(store.AccountProducts);

    public Task<AccountProductMutationResult> CreateAccountProductAsync(AccountProduct product, string actorEmail, CancellationToken ct = default)
    {
        var account = store.Accounts.FirstOrDefault(a => a.Id == product.AccountId);
        if (account is null) return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.AccountNotFound));
        product.Id = $"ap-{Guid.NewGuid():N}"[..12];
        product.AccountName = account.Name;
        product.ProductName = product.ProductName.Trim();
        store.AccountProducts.Insert(0, product);
        return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.Success, product));
    }

    public Task<AccountProductMutationResult> UpdateAccountProductAsync(string id, AccountProduct updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.AccountProducts.FindIndex(p => p.Id == id);
        if (idx < 0) return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.NotFound));
        var existing = store.AccountProducts[idx];
        updated.Id = id;
        updated.AccountId = existing.AccountId;
        updated.AccountName = existing.AccountName;
        updated.ProductName = updated.ProductName.Trim();
        store.AccountProducts[idx] = updated;
        return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.Success, updated));
    }

    public Task<IReadOnlyList<SupportCase>> GetCasesAsync(int? closedSinceDays = null, string? accountId = null, CancellationToken ct = default)
    {
        // Demo data has no closed date, so the last update (or the opened date) stands in for it. Both are ISO, so they sort as text.
        var cutoff = closedSinceDays is { } days ? DateTime.UtcNow.AddDays(-days).ToString("yyyy-MM-dd") : null;
        return Task.FromResult<IReadOnlyList<SupportCase>>(store.Cases
            .Where(c => string.IsNullOrEmpty(accountId) || c.AccountId == accountId)
            .Where(c => cutoff is null || c.IsActive
                || string.CompareOrdinal(string.IsNullOrEmpty(c.LastUpdatedAt) ? c.OpenedAt : c.LastUpdatedAt, cutoff) >= 0)
            .ToList());
    }

    public Task<ServiceNowPreviewResult> RaiseCaseInServiceNowAsync(string id, CancellationToken ct = default)
        => Task.FromResult(new ServiceNowPreviewResult(409, "ServiceNow previews need the database."));

    public Task<SummaryRequestResult> RequestCaseSummaryAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(new SummaryRequestResult(409, "AI summaries need the database."));

    public Task<SupportCase> CreateCaseAsync(SupportCase supportCase, string actorEmail, CancellationToken ct = default)
    {
        supportCase.Id = string.IsNullOrWhiteSpace(supportCase.Id) ? $"cas-{Guid.NewGuid():N}"[..12] : supportCase.Id;
        if (string.IsNullOrWhiteSpace(supportCase.CaseNumber))
        {
            supportCase.CaseNumber = $"CS-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
        }
        if (string.IsNullOrWhiteSpace(supportCase.OpenedAt))
        {
            supportCase.OpenedAt = DateTime.UtcNow.ToString("yyyy-MM-dd");
        }
        // ServiceNow details only come from the ServiceNow sync (CaseRules).
        supportCase.CaseSource = CaseRules.Internal;
        supportCase.IsActive = SharedCase.ActiveFor(supportCase.State, supportCase.IsActive);
        supportCase.ServiceNowId = string.Empty;
        supportCase.UpdatedOnSn = string.Empty;
        supportCase.LastUpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        store.Cases.Insert(0, supportCase);
        return Task.FromResult(supportCase);
    }

    public Task<SupportCase?> UpdateCaseAsync(string id, SupportCase updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Cases.FindIndex(c => c.Id == id);
        if (idx < 0) return Task.FromResult<SupportCase?>(null);
        var existing = store.Cases[idx];
        updated.Id = id;
        // The server owns where a case came from and its ServiceNow details (CaseRules).
        updated.CaseSource = existing.CaseSource;
        updated.IsActive = SharedCase.ActiveFor(updated.State, updated.IsActive);
        updated.ServiceNowId = existing.ServiceNowId;
        updated.UpdatedOnSn = existing.UpdatedOnSn;
        updated.CustomerReference = existing.CustomerReference;
        updated.ClosedAt = updated.State is "Closed" or "Resolved"
            ? (string.IsNullOrEmpty(existing.ClosedAt) ? DateTime.UtcNow.ToString("yyyy-MM-dd") : existing.ClosedAt)
            : existing.ClosedAt;
        updated.LastUpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        if (CaseRules.VendorTickLocked(existing.CaseSource, existing.ServiceNowId))
        {
            updated.IsVendorCase = existing.IsVendorCase;
        }
        store.Cases[idx] = updated;
        return Task.FromResult<SupportCase?>(updated);
    }

    public Task<bool> DeleteCaseAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Cases.RemoveAll(c => c.Id == id) > 0);

    public Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ServiceNowAccountMapping>>(store.Mappings);

    public Task<ServiceNowAccountMapping> CreateMappingAsync(ServiceNowAccountMapping mapping, string actorEmail, CancellationToken ct = default)
    {
        mapping.Id = string.IsNullOrWhiteSpace(mapping.Id) ? $"map-{Guid.NewGuid():N}"[..12] : mapping.Id;
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        if (string.IsNullOrWhiteSpace(mapping.FirstSeen)) mapping.FirstSeen = today;
        if (string.IsNullOrWhiteSpace(mapping.LastSeen)) mapping.LastSeen = today;
        store.Mappings.Insert(0, mapping);
        return Task.FromResult(mapping);
    }

    public Task<ServiceNowAccountMapping?> UpdateMappingAsync(string id, ServiceNowAccountMapping updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Mappings.FindIndex(m => m.Id == id);
        if (idx < 0) return Task.FromResult<ServiceNowAccountMapping?>(null);
        updated.Id = id;
        if (!string.IsNullOrWhiteSpace(updated.MappedAccountId))
        {
            var acc = store.Accounts.FirstOrDefault(a => a.Id == updated.MappedAccountId);
            if (acc is not null) updated.MappedAccountName = acc.Name;
            if (string.IsNullOrWhiteSpace(updated.Status) || updated.Status == "Pending") updated.Status = "Mapped";
        }
        store.Mappings[idx] = updated;
        return Task.FromResult<ServiceNowAccountMapping?>(updated);
    }

    public Task<bool> DeleteMappingAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Mappings.RemoveAll(m => m.Id == id) > 0);

    public Task<PageStudioStateDto> GetPageStudioAsync(CancellationToken ct = default)
        => Task.FromResult(new PageStudioStateDto(
            new Dictionary<string, PageOverride>(store.PageOverrides),
            store.CustomPages.ToList()));

    public Task<PageOverride> SavePageOverrideAsync(PageOverride pageOverride, string actorEmail, CancellationToken ct = default)
    {
        pageOverride.UpdatedBy = string.IsNullOrWhiteSpace(pageOverride.UpdatedBy) ? actorEmail : pageOverride.UpdatedBy;
        pageOverride.UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-dd");
        store.PageOverrides[pageOverride.RoutePath] = pageOverride;
        return Task.FromResult(pageOverride);
    }

    public Task<bool> DeletePageOverrideAsync(string routePath, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.PageOverrides.Remove(routePath));

    public Task<CustomPage> SaveCustomPageAsync(CustomPage customPage, string actorEmail, CancellationToken ct = default)
    {
        customPage.Slug = customPage.Slug.Trim().ToLowerInvariant();
        customPage.UpdatedBy = string.IsNullOrWhiteSpace(customPage.UpdatedBy) ? actorEmail : customPage.UpdatedBy;
        customPage.UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-dd");
        store.CustomPages.RemoveAll(p => p.Slug == customPage.Slug);
        store.CustomPages.Add(customPage);
        return Task.FromResult(customPage);
    }

    public Task<bool> DeleteCustomPageAsync(string slug, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.CustomPages.RemoveAll(p => string.Equals(p.Slug, slug, StringComparison.OrdinalIgnoreCase)) > 0);

    public Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AppUser>>(store.Users);

    public Task<CreateUserResult> CreateUserAsync(
        CreateUserPayload payload,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(payload.FullName))
            throw new ArgumentException("Full name is required.");

        if (string.IsNullOrWhiteSpace(payload.Email) || !payload.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
            throw new ArgumentException($"Invalid role '{payload.Role}'.");

        var email = payload.Email.Trim();
        if (store.Users.Any(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A user with this email already exists.");

        string temporaryPassword;
        if (string.IsNullOrWhiteSpace(payload.TemporaryPassword))
        {
            var bytes = RandomNumberGenerator.GetBytes(9);
            temporaryPassword = $"S@mSync-{Convert.ToHexString(bytes)[..12]}";
        }
        else
        {
            temporaryPassword = payload.TemporaryPassword.Trim();
            if (temporaryPassword.Length < 12)
                throw new ArgumentException("Temporary password must be at least 12 characters.");
        }

        var user = new AppUser
        {
            Id = $"usr-{Guid.NewGuid():N}"[..12],
            FullName = payload.FullName.Trim(),
            Email = email,
            Role = normalizedRole,
            TeamName = string.IsNullOrWhiteSpace(payload.TeamName) ? null : payload.TeamName.Trim(),
            Specialties = string.IsNullOrWhiteSpace(payload.Specialties) ? null : payload.Specialties.Trim(),
            ServiceNowId = string.IsNullOrWhiteSpace(payload.ServiceNowId) ? null : payload.ServiceNowId.Trim(),
            IsActive = payload.IsActive,
        };
        store.Users.Add(user);
        return Task.FromResult(new CreateUserResult(user, temporaryPassword));
    }

    public Task<AppUser?> UpdateUserAsync(
        string id,
        UpdateUserPayload payload,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        var user = store.Users.FirstOrDefault(u => u.Id == id);
        if (user is null) return Task.FromResult<AppUser?>(null);

        if (string.IsNullOrWhiteSpace(payload.FullName))
            throw new ArgumentException("Full name is required.");

        if (string.IsNullOrWhiteSpace(payload.Email) || !payload.Email.Contains('@'))
            throw new ArgumentException("A valid email address is required.");

        var normalizedRole = Roles.All.FirstOrDefault(
            r => string.Equals(r, payload.Role?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (normalizedRole is null)
            throw new ArgumentException($"Invalid role '{payload.Role}'.");

        var email = payload.Email.Trim();
        if (store.Users.Any(u => u.Id != user.Id && string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Another user already uses this email address.");

        if (user.Role == Roles.Admin && user.IsActive &&
            (normalizedRole != Roles.Admin || !payload.IsActive))
        {
            var otherActiveAdmins = store.Users.Any(u => u.Id != user.Id && u.Role == Roles.Admin && u.IsActive);
            if (!otherActiveAdmins)
                throw new ArgumentException("Cannot remove or deactivate the last active administrator.");
        }

        user.FullName = payload.FullName.Trim();
        user.Email = email;
        user.Role = normalizedRole;
        user.TeamName = string.IsNullOrWhiteSpace(payload.TeamName) ? null : payload.TeamName.Trim();
        user.Specialties = string.IsNullOrWhiteSpace(payload.Specialties) ? null : payload.Specialties.Trim();
        user.ServiceNowId = string.IsNullOrWhiteSpace(payload.ServiceNowId) ? null : payload.ServiceNowId.Trim();
        user.IsActive = payload.IsActive;

        return Task.FromResult<AppUser?>(user);
    }

    public Task<bool> DeleteUserAsync(string id, Guid? actorUserId, CancellationToken ct = default)
    {
        var user = store.Users.FirstOrDefault(u => u.Id == id);
        if (user is null) return Task.FromResult(false);

        if (user.Role == Roles.Admin && user.IsActive)
        {
            var otherActiveAdmins = store.Users.Any(u => u.Id != user.Id && u.Role == Roles.Admin && u.IsActive);
            if (!otherActiveAdmins)
                throw new ArgumentException("Cannot remove the last active administrator.");
        }

        store.Users.Remove(user);
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<TimelineNote>> GetNotesAsync(string? entityType, string? entityId, CancellationToken ct = default)
    {
        IEnumerable<TimelineNote> query = store.Notes;
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(n => n.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(n => n.EntityId == entityId);
        return Task.FromResult<IReadOnlyList<TimelineNote>>(query.ToList());
    }

    public Task<TimelineNote> CreateNoteAsync(TimelineNote note, string actorEmail, CancellationToken ct = default)
    {
        note.Id = string.IsNullOrWhiteSpace(note.Id) ? $"note-{Guid.NewGuid():N}"[..12] : note.Id;
        note.AuthorEmail = actorEmail;
        store.Notes.Insert(0, note);
        return Task.FromResult(note);
    }

    public Task<NoteDeleteResult> DeleteNoteAsync(string id, string actorEmail, bool canDeleteAny, CancellationToken ct = default)
    {
        var note = store.Notes.FirstOrDefault(n => n.Id == id);
        if (note is null) return Task.FromResult(NoteDeleteResult.NotFound);
        if (!canDeleteAny && !string.Equals(note.AuthorEmail, actorEmail, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(NoteDeleteResult.NotAllowed);
        // Only this note: the browser picks ids here, so another note could share one.
        store.Notes.Remove(note);
        return Task.FromResult(NoteDeleteResult.Deleted);
    }

    public Task<IReadOnlyList<AccountActivity>> GetActivitiesAsync(string? accountId, string? followUpDueBy, CancellationToken ct = default)
    {
        var accounts = store.Accounts.Select(a => a.Id).ToHashSet();
        IEnumerable<AccountActivity> query = store.Activities.Where(a => accounts.Contains(a.AccountId));
        if (!string.IsNullOrWhiteSpace(accountId)) query = query.Where(a => a.AccountId == accountId);
        if (!string.IsNullOrWhiteSpace(followUpDueBy))
            query = query.Where(a => !a.FollowUpDone && !string.IsNullOrEmpty(a.FollowUpDate)
                && string.CompareOrdinal(a.FollowUpDate, followUpDueBy) <= 0);
        return Task.FromResult<IReadOnlyList<AccountActivity>>(query.OrderByDescending(a => a.Date, StringComparer.Ordinal).ToList());
    }

    public Task<IReadOnlyDictionary<string, string>> GetLastTouchAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<string, string>>(store.Activities
            .GroupBy(a => a.AccountId)
            .ToDictionary(g => g.Key, g => g.Max(a => a.Date)!));

    public Task<AccountActivity?> CreateActivityAsync(AccountActivity activity, string actorEmail, CancellationToken ct = default)
    {
        if (store.Accounts.All(a => a.Id != activity.AccountId)) return Task.FromResult<AccountActivity?>(null);
        activity.Id = $"activity-{Guid.NewGuid():N}";
        activity.AuthorEmail = actorEmail;
        activity.AuthorName = store.Users.FirstOrDefault(u => u.Email.Equals(actorEmail, StringComparison.OrdinalIgnoreCase))?.FullName
            ?? actorEmail;
        store.Activities.Add(activity);
        return Task.FromResult<AccountActivity?>(activity);
    }

    public Task<AccountActivity?> GetActivityAsync(string id, CancellationToken ct = default)
        => Task.FromResult(store.Activities.FirstOrDefault(a => a.Id == id));

    public Task<AccountActivity?> UpdateActivityAsync(string id, AccountActivity activity, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Activities.FindIndex(a => a.Id == id);
        if (idx < 0) return Task.FromResult<AccountActivity?>(null);
        var current = store.Activities[idx];
        activity.Id = id;
        activity.AccountId = current.AccountId;
        activity.AuthorEmail = current.AuthorEmail;
        activity.AuthorName = current.AuthorName;
        store.Activities[idx] = activity;
        return Task.FromResult<AccountActivity?>(activity);
    }

    public Task<bool> DeleteActivityAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Activities.RemoveAll(a => a.Id == id) > 0);

    public Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(
        Guid? recipientUserId,
        bool unreadOnly = false,
        CancellationToken ct = default)
    {
        IEnumerable<NotificationDto> query = _notifications;
        if (unreadOnly)
        {
            query = query.Where(n => !n.IsRead);
        }

        return Task.FromResult<IReadOnlyList<NotificationDto>>(query.ToList());
    }

    public Task<NotificationSummaryDto> GetNotificationSummaryAsync(
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        var total = _notifications.Count;
        var unread = _notifications.Count(n => !n.IsRead);
        return Task.FromResult(new NotificationSummaryDto(unread, total));
    }

    public Task<bool> MarkNotificationReadAsync(
        string id,
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        var item = _notifications.FirstOrDefault(n => n.Id == id);
        if (item is null) return Task.FromResult(false);
        item.IsRead = true;
        item.ReadAt = DateTimeOffset.UtcNow.ToString("O");
        return Task.FromResult(true);
    }

    public Task<int> MarkAllNotificationsReadAsync(
        Guid? recipientUserId,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var count = 0;
        foreach (var item in _notifications.Where(n => !n.IsRead))
        {
            item.IsRead = true;
            item.ReadAt = now;
            count++;
        }

        return Task.FromResult(count);
    }

    public Task<NotificationPreferencesDto> GetNotificationPreferencesAsync(
        Guid? userId,
        CancellationToken ct = default)
        => Task.FromResult(_preferences);

    public Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(
        Guid? userId,
        NotificationPreferencesDto preferences,
        CancellationToken ct = default)
    {
        _preferences = preferences;
        return Task.FromResult(_preferences);
    }

    public Task<int> DispatchDirectNotificationsAsync(
        AdminNotificationDispatch dispatch,
        CancellationToken ct = default)
    {
        var eventType = string.Equals(dispatch.Audience, "all", StringComparison.OrdinalIgnoreCase)
            ? "samsync.admin.announcement"
            : "samsync.admin.direct";

        _notifications.Insert(0, new NotificationDto
        {
            Id = $"ntf-{Guid.NewGuid():N}"[..12],
            SourceApp = "samsync",
            EventType = eventType,
            Title = dispatch.Title,
            Message = dispatch.Message,
            DeepLinkUrl = dispatch.DeepLinkUrl,
            IsRead = false,
            CreatedAt = DateTimeOffset.UtcNow.ToString("O")
        });

        var activeUsers = store.Users.Where(u => u.IsActive).ToList();
        var count = dispatch.Audience.ToLowerInvariant() switch
        {
            "all" => activeUsers.Count,
            "users" => dispatch.RecipientUserIds?.Count ?? 1,
            "roles" => activeUsers.Count(u =>
                dispatch.RecipientRoles?.Contains(u.Role, StringComparer.OrdinalIgnoreCase) == true),
            _ => 1
        };

        return Task.FromResult(Math.Max(1, count));
    }
}
