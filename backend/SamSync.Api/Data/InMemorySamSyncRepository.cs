using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData;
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

    // shortcut: no rollback here; the bulk update validates every record before the first write, so only a record
    // removed mid-save can leave a part-applied batch. Local demo data only.
    public Task<bool> InTransactionAsync(Func<Task<bool>> work, CancellationToken ct = default) => work();

    // The in-memory store keeps no audit log.
    public Task AuditBulkUpdateAsync(string recordType, string id, object diff, string actorEmail, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken ct = default)
    {
        foreach (var a in store.Accounts) a.Platforms = a.AllPlatforms();
        return Task.FromResult<IReadOnlyList<Account>>(store.Accounts);
    }

    public Task<Account> CreateAccountAsync(Account account, string actorEmail, CancellationToken ct = default)
    {
        account.Id = string.IsNullOrWhiteSpace(account.Id) ? $"acc-{Guid.NewGuid():N}"[..12] : account.Id;
        account.DeviceCountSource = null;
        account.DeviceCountSetAt = account.DeviceCount is null ? null : DateTimeOffset.UtcNow.ToString("o");
        ApplyPeople(account, new Account());
        account.Platforms = account.AllPlatforms();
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
        updated.AccountManagerSetLocallyAt = AccountFieldOptions.AccountManagerKey(current.AccountManager) != AccountFieldOptions.AccountManagerKey(updated.AccountManager)
            ? DateTimeOffset.UtcNow.ToString("o") : current.AccountManagerSetLocallyAt;
        // Same rule as PostgresSamSyncRepository: a hand edit clears the Snow Atlas source
        var handEdited = current.DeviceCount != updated.DeviceCount;
        updated.DeviceCountSource = handEdited || updated.DeviceCount is null ? null : current.DeviceCountSource;
        updated.DeviceCountSetAt = updated.DeviceCount is null ? null : handEdited ? DateTimeOffset.UtcNow.ToString("o") : current.DeviceCountSetAt;
        ApplyHotChange(updated, actorEmail);
        ApplyPeople(updated, current);
        // Same rule as PostgresSamSyncRepository: no list sent keeps the other platforms
        updated.Platforms ??= current.AllPlatforms().Where(p => !p.IsMain).ToList();
        updated.Platforms = updated.AllPlatforms();
        store.Accounts[idx] = updated;
        return Task.FromResult<Account?>(updated);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private void ApplyPeople(Account a, Account saved)
    {
        (a.SamSupportOwnerUserId, a.SamSupportOwner) = Person(a.SamSupportOwnerUserId, a.SamSupportOwner, saved.SamSupportOwnerUserId, saved.SamSupportOwner);
        (a.IntelligenceAnalystUserId, a.IntelligenceAnalyst) = Person(a.IntelligenceAnalystUserId, a.IntelligenceAnalyst, saved.IntelligenceAnalystUserId, saved.IntelligenceAnalyst);
        (a.L3EscalationUserId, a.L3Escalation) = Person(a.L3EscalationUserId, a.L3Escalation, saved.L3EscalationUserId, saved.L3Escalation);
        // Issue #535: a typed name, tidied like db/108; a case-only change of the same name is kept
        a.ItxmSpecialist = Tidy(a.ItxmSpecialist);
        if (AccountFieldOptions.AccountManagerKey(a.ItxmSpecialist) != AccountFieldOptions.AccountManagerKey(saved.ItxmSpecialist))
            a.ItxmSpecialist = store.Accounts.Where(o => o.Id != a.Id).Select(o => o.ItxmSpecialist)
                .FirstOrDefault(n => AccountFieldOptions.AccountManagerKey(n) == AccountFieldOptions.AccountManagerKey(a.ItxmSpecialist) && n.Length > 0) ?? a.ItxmSpecialist;
    }

    /// <summary>
    /// Issue #486, as the Postgres repository does it: a person is set by user id and the name follows the user. With no id,
    /// a name sent back unchanged (one from before that matched no user) stays; anything else means nobody.
    /// </summary>
    private (string Id, string Name) Person(string? userId, string? sentName, string? savedId, string? savedName)
    {
        if (!string.IsNullOrEmpty(userId) && store.Users.FirstOrDefault(u => u.Id == userId) is { } user) return (user.Id, user.FullName);
        return string.IsNullOrEmpty(userId) && !string.IsNullOrWhiteSpace(sentName) && sentName == savedName
            ? (savedId ?? string.Empty, savedName)
            : (string.Empty, string.Empty);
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
            account.HotSince = HotCustomerRules.SinceValue(HotCustomerRules.ParseSince(open.StartedAt));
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

    public Task<IReadOnlyList<string>> GetAccountManagersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>(store.Accounts
            .Select(a => Tidy(a.AccountManager))
            .Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList());

    public Task<IReadOnlyList<string>> GetItxmSpecialistsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>(store.Accounts
            .Select(a => Tidy(a.ItxmSpecialist))
            .Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList());

    private static string Tidy(string? name) => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public async Task<IReadOnlyList<HotCustomerPeriod>> GetAccountHotHistoryAsync(string accountId, CancellationToken ct = default)
        => (await GetHotHistoryAsync(ct)).Where(p => p.AccountId == accountId).ToList();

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
        var result = OrbitIndicatorReader.Map(OrbitIndicatorReader.ById(rows)(account.Id), store.OrbitScoreHistory.GetValueOrDefault(account.Id));
        result.CustomerJourneyStage = CustomerJourneyStage.FromInMemory(account, store, result.TechnicalHealth is not null, CustomerJourneyStage.UkToday(DateTimeOffset.UtcNow));
        return Task.FromResult<OrbitIndicators?>(result);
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
        return Task.FromResult<SnowAtlasSummary?>(SnowAtlasReader.Build(mine.Connections, latest, store.LicencePositions.GetValueOrDefault(accountId)));
    }

    public Task<SnowSlmSummary?> GetSnowSlmAsync(string accountId, CancellationToken ct = default)
    {
        Account? account;
        lock (store.Accounts) account = store.Accounts.FirstOrDefault(a => a.Id == accountId);
        if (account is null) return Task.FromResult<SnowSlmSummary?>(null);
        if (store.SnowSlm is not { } all) return Task.FromResult<SnowSlmSummary?>(new SnowSlmSummary { Status = SnowSlmReader.Unavailable });
        if (!all.TryGetValue(accountId, out var mine)) return Task.FromResult<SnowSlmSummary?>(SnowSlmReader.Build([], null));
        var latest = mine.Checks.Where(c => c.SourcePlatform == "SnowSLM").OrderByDescending(c => c.CheckedAt).FirstOrDefault();
        return Task.FromResult<SnowSlmSummary?>(SnowSlmReader.Build(mine.Connections, latest));
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetOptionListsAsync(CancellationToken ct = default)
        => Task.FromResult(OptionLists.Seeded);

    public Task<bool> DeleteAccountAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (store.Accounts.RemoveAll(a => a.Id == id) == 0) return Task.FromResult(false);
        foreach (var child in store.Accounts.Where(a => a.ParentAccountId == id)) child.ParentAccountId = string.Empty;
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

    public Task<IReadOnlyList<ServiceOption>> GetServicesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ServiceOption>>(store.Services);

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
        => Task.FromResult<IReadOnlyList<ConsultancyProject>>(store.Projects.Select(Timed).ToList());

    // The same two things the database repository works out on read (ProjectTime)
    private ConsultancyProject Timed(ConsultancyProject p)
    {
        string Reason(string id, string kind) => ProjectTime.IsOpen(p.Status) && store.Users.FirstOrDefault(u => u.Id == id) is { } u
            ? ProjectTime.ReplaceReason(!u.IsActive, u.TeamName, kind) : "";
        p.Time = ProjectTime.Summary(p.SowRequired, p.EstimatedHours,
            store.Tasks.Where(t => t.ProjectId == p.Id).Select(t => new TaskHours(t.EstimatedHours, t.ActualHours, t.Status == SowRules.Completed)).ToList());
        (p.ConsultantReplaceReason, p.CjtReplaceReason) = (Reason(p.ConsultantUserId, TeamWork.Projects), Reason(p.CjtUserId, TeamWork.ProjectCjt));
        (p.ConsultantNeedsReplacing, p.CjtNeedsReplacing) = (p.ConsultantReplaceReason.Length > 0, p.CjtReplaceReason.Length > 0);
        return p;
    }

    public Task<ConsultancyProject> CreateProjectAsync(ConsultancyProject project, string actorEmail, CancellationToken ct = default)
    {
        project.Id = string.IsNullOrWhiteSpace(project.Id) ? $"prj-{Guid.NewGuid():N}"[..12] : project.Id;
        if (string.IsNullOrEmpty(project.ConsultantUserId))
            project.ConsultantUserId = store.Users.FirstOrDefault(u => u.Email.Equals(actorEmail, StringComparison.OrdinalIgnoreCase))?.Id ?? string.Empty;
        (project.ConsultantUserId, project.Consultant) = Person(project.ConsultantUserId, null, null, null);
        (project.CjtUserId, project.Cjt) = Person(project.CjtUserId, null, null, null);
        store.Projects.Insert(0, project);
        return Task.FromResult(Timed(project));
    }

    public Task<ConsultancyProject?> UpdateProjectAsync(string id, ConsultancyProject updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Projects.FindIndex(p => p.Id == id);
        if (idx < 0) return Task.FromResult<ConsultancyProject?>(null);
        updated.Id = id;
        (updated.ConsultantUserId, updated.Consultant) = Person(updated.ConsultantUserId, null, null, null);
        (updated.CjtUserId, updated.Cjt) = Person(updated.CjtUserId, null, null, null);
        store.Projects[idx] = updated;
        return Task.FromResult<ConsultancyProject?>(Timed(updated));
    }

    public Task<bool> DeleteProjectAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Projects.RemoveAll(p => p.Id == id) > 0);

    public Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ConsultancyTask>>(store.Tasks);

    // No project here needs a SOW, so nothing is ever flagged
    public Task<ConsultancyTask?> ConfirmTaskAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(store.Tasks.FirstOrDefault(t => t.Id == id));

    public Task<ConsultancyTask> CreateTaskAsync(ConsultancyTask task, string actorEmail, CancellationToken ct = default)
    {
        task.Id = string.IsNullOrWhiteSpace(task.Id) ? $"tsk-{Guid.NewGuid():N}"[..12] : task.Id;
        ProjectTime.CheckCompleting(!string.IsNullOrEmpty(task.ProjectId), SowRules.NewStatus, task.Status, task.ActualHours);
        (task.AssignedUserId, task.AssignedTo) = Person(task.AssignedUserId, null, null, null);
        store.Tasks.Insert(0, task);
        return Task.FromResult(task);
    }

    public Task<ConsultancyTask?> UpdateTaskAsync(string id, ConsultancyTask updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Tasks.FindIndex(t => t.Id == id);
        if (idx < 0) return Task.FromResult<ConsultancyTask?>(null);
        updated.Id = id;
        ProjectTime.CheckCompleting(!string.IsNullOrEmpty(updated.ProjectId), store.Tasks[idx].Status, updated.Status, updated.ActualHours);
        (updated.AssignedUserId, updated.AssignedTo) = Person(updated.AssignedUserId, null, null, null);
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
        if (string.IsNullOrEmpty(document.ConsultantUserId))
            document.ConsultantUserId = store.Users.FirstOrDefault(u => u.Email.Equals(actorEmail, StringComparison.OrdinalIgnoreCase))?.Id ?? string.Empty;
        (document.ConsultantUserId, document.Consultant) = Person(document.ConsultantUserId, null, null, null);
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
        (updated.ConsultantUserId, updated.Consultant) = Person(updated.ConsultantUserId, null, null, null);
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

    public Task<AdviceCases?> GetAdviceCasesAsync(string documentId, CancellationToken ct = default)
        => Task.FromResult(store.Documents.FirstOrDefault(d => d.Id == documentId) is { } doc
            ? new AdviceCases(doc.AccountName, store.Accounts.FirstOrDefault(a => a.Id == doc.AccountId)?.ServiceNowId ?? string.Empty, [])
            : null);

    public Task<AdviceCaseResult> RaiseAdviceCaseAsync(string documentId, string recommendationId, AdviceCaseRequest request, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(new AdviceCaseResult(409, "ServiceNow case requests need the database."));

    public Task<MasterServer?> GetServerAsync(string id, CancellationToken ct = default)
        => Task.FromResult(store.Servers.FirstOrDefault(s => s.Id == id) is { } s ? HydrateServer(s, DateTimeOffset.UtcNow) : null);

    public Task<IReadOnlyList<ServerHistoryDay>> GetServerHistoryAsync(string id, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ServerHistoryDay>>([]);

    public async Task<IReadOnlyList<MasterServer>> GetAccountServersAsync(Account account, CancellationToken ct = default)
        => (await GetServersAsync(ct)).Where(s => s.AccountId == account.Id || (s.LinkedAccountIds?.Contains(account.Id) ?? false)
            || (s.ImpactedAccounts?.Any(i => i.Id == account.Id) ?? false)
            || (s.HostingType == "SPE" && account.SpeEnvironmentsOf().Contains(s.SpeEnvironment))).ToList();

    public Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        return Task.FromResult<IReadOnlyList<MasterServer>>(store.Servers.Select(s => HydrateServer(s, now)).ToList());
    }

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
        var hostingType = ServerValidation.NormalizeHostingType(server.HostingType);
        server.HostingType = hostingType;
        server.SpeEnvironment = ServerValidation.NormalizeSpeEnvironment(hostingType, server.SpeEnvironment);
        var linked = (server.LinkedAccountIds ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToList();
        foreach (var lid in linked)
        {
            if (store.Accounts.All(a => a.Id != lid))
            {
                return Task.FromResult(new ServerMutationResult(ServerMutationStatus.AccountNotFound));
            }
        }
        if (hostingType == "Dedicated" && !string.IsNullOrWhiteSpace(server.AccountId) && !linked.Contains(server.AccountId))
        {
            linked.Add(server.AccountId);
        }
        server.LinkedAccountIds = linked;
        server.Id = $"srv-{Guid.NewGuid():N}"[..12];
        server.CpuUsagePercent = 0;
        server.RamUsageGb = 0;
        server.Drives = [];
        server.Services = [];
        server.Automations = [];
        server.LastTelemetryAt = null;
        server.MonitorRag = null;
        server.Folders = null;
        server.Database = null;
        server.CreatedAt = DateTimeOffset.UtcNow.ToString("O");
        server.CreatedByName = store.Users.FirstOrDefault(u => u.Email.Equals(actorEmail, StringComparison.OrdinalIgnoreCase))?.FullName;
        server.LastRejectedAt = null;
        server.LastRejectedReason = null;
        store.Servers.Add(server);
        return Task.FromResult(new ServerMutationResult(ServerMutationStatus.Success, HydrateServer(server, DateTimeOffset.UtcNow)));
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

        var hostingType = ServerValidation.NormalizeHostingType(updated.HostingType);
        var accountId = string.IsNullOrWhiteSpace(updated.AccountId) ? existing.AccountId : updated.AccountId;
        var customerChanged = accountId != existing.AccountId;
        var account = store.Accounts.FirstOrDefault(a => a.Id == accountId);
        if (customerChanged && account is null) return Task.FromResult(new ServerMutationResult(ServerMutationStatus.AccountNotFound));

        var linked = (updated.LinkedAccountIds ?? existing.LinkedAccountIds ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x) && !(customerChanged && x == existing.AccountId))
            .Distinct(StringComparer.Ordinal).ToList();
        if (hostingType == "Dedicated" && !string.IsNullOrEmpty(accountId) && !linked.Contains(accountId)) linked.Add(accountId);
        if (linked.Any(lid => store.Accounts.All(a => a.Id != lid)))
        {
            return Task.FromResult(new ServerMutationResult(ServerMutationStatus.AccountNotFound));
        }

        // Telemetry is not editable.
        updated.Id = id;
        updated.ServerName = name;
        updated.AccountId = accountId;
        updated.AccountName = customerChanged ? account!.Name : existing.AccountName;
        updated.CreatedAt = existing.CreatedAt;
        updated.CreatedByName = existing.CreatedByName;
        updated.LastRejectedAt = existing.LastRejectedAt;
        updated.LastRejectedReason = existing.LastRejectedReason;
        updated.HostingType = hostingType;
        updated.SpeEnvironment = ServerValidation.NormalizeSpeEnvironment(hostingType, updated.SpeEnvironment);
        updated.LinkedAccountIds = linked;
        updated.CpuUsagePercent = existing.CpuUsagePercent;
        updated.RamUsageGb = existing.RamUsageGb;
        updated.Drives = existing.Drives;
        updated.Services = existing.Services;
        updated.Automations = existing.Automations;
        updated.LastTelemetryAt = existing.LastTelemetryAt;
        updated.MonitorRag = existing.MonitorRag;
        updated.Folders = existing.Folders;
        updated.Database = existing.Database;
        store.Servers[idx] = updated;
        return Task.FromResult(new ServerMutationResult(ServerMutationStatus.Success, HydrateServer(updated, DateTimeOffset.UtcNow)));
    }

    public Task<bool> DeleteServerAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        // The database does this through db/158's ON DELETE CASCADE
        store.ApiClients.RemoveAll(c => c.ServerId == id);
        return Task.FromResult(store.Servers.RemoveAll(s => s.Id == id) > 0);
    }

    public Task ReplaceMonitorClientAsync(SharedApiClient client, string actorEmail, CancellationToken ct = default)
    {
        store.ApiClients.RemoveAll(c => c.ServerId == client.ServerId);
        store.ApiClients.Add(client);
        return Task.CompletedTask;
    }

    public Task RecordHeartbeatRejectionAsync(ServerHeartbeatRequest heartbeat, string reason, CancellationToken ct = default)
    {
        var name = heartbeat.ServerName?.Trim();
        var server = store.Servers.FirstOrDefault(s => s.Id == heartbeat.ServerId?.Trim())
            ?? store.Servers.FirstOrDefault(s => s.ServerName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (server is not null)
        {
            server.LastRejectedAt = DateTimeOffset.UtcNow.ToString("O");
            server.LastRejectedReason = reason;
        }
        return Task.CompletedTask;
    }

    public Task<ServerMutationResult> RecordServerHeartbeatAsync(ServerHeartbeatRequest heartbeat, CancellationToken ct = default)
    {
        MasterServer? server = null;
        if (!string.IsNullOrWhiteSpace(heartbeat.ServerId))
        {
            server = store.Servers.FirstOrDefault(s => s.Id == heartbeat.ServerId.Trim());
            if (server is null)
            {
                RecordHeartbeatRejectionAsync(heartbeat, ServerMonitorRules.UnknownServerId, ct);
                return Task.FromResult(new ServerMutationResult(ServerMutationStatus.NotFound));
            }
        }
        else
        {
            var name = heartbeat.ServerName.Trim();
            var accountId = heartbeat.AccountId?.Trim() ?? string.Empty;
            server = store.Servers.FirstOrDefault(s => s.ServerName.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (server is not null && accountId.Length > 0 && server.AccountId != accountId
                && !(server.LinkedAccountIds?.Contains(accountId) ?? false))
            {
                server.LastRejectedAt = DateTimeOffset.UtcNow.ToString("O");
                server.LastRejectedReason = ServerMonitorRules.WrongCustomer;
                return Task.FromResult(new ServerMutationResult(ServerMutationStatus.WrongCustomer));
            }

            if (server is null)
            {
                var account = string.IsNullOrWhiteSpace(accountId)
                    ? null
                    : store.Accounts.FirstOrDefault(a => a.Id == accountId);
                if (account is null) return Task.FromResult(new ServerMutationResult(ServerMutationStatus.AccountNotFound));

                if (store.Servers.Any(s => s.ServerName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    return Task.FromResult(new ServerMutationResult(ServerMutationStatus.NameTaken));
                }

                server = new MasterServer
                {
                    Id = $"srv-{Guid.NewGuid():N}"[..12],
                    ServerName = name,
                    AccountId = account.Id,
                    AccountName = account.Name,
                    Owner = "Softcat Owned",
                    Purpose = string.IsNullOrWhiteSpace(heartbeat.Purpose) ? "SLM" : heartbeat.Purpose.Trim(),
                    HostingType = "Dedicated",
                    LinkedAccountIds = [account.Id]
                };
                store.Servers.Add(server);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var telemetryAt = heartbeat.CheckedAt is { } checkedAt && checkedAt <= now ? checkedAt : now;
        var ramTotalGb = heartbeat.RamTotalGb is > 0 ? heartbeat.RamTotalGb.Value : server.RamGb;
        var eval = ServerMonitorRules.Evaluate(heartbeat, ramTotalGb);
        var previousRag = server.MonitorRag ?? "Green";

        if (!string.IsNullOrWhiteSpace(heartbeat.Purpose)) server.Purpose = heartbeat.Purpose.Trim();
        if (!string.IsNullOrWhiteSpace(heartbeat.OperatingSystem)) server.OperatingSystem = heartbeat.OperatingSystem.Trim();
        if (heartbeat.RamTotalGb is > 0) server.RamGb = heartbeat.RamTotalGb.Value;

        server.CpuUsagePercent = heartbeat.CpuUsagePercent;
        server.RamUsageGb = Math.Round(heartbeat.RamUsageGb, 2);
        server.Drives = heartbeat.Drives ?? [];
        server.Services = heartbeat.Services ?? [];
        server.Folders = eval.Folders;
        server.Database = eval.Database;
        server.MonitorRag = eval.MonitorRag;
        server.LastTelemetryAt = telemetryAt.ToString("O");

        var hydrated = HydrateServer(server, now);
        if (ServerMonitorRules.IsWorseRag(previousRag, eval.MonitorRag))
        {
            var scopeLabel = hydrated.HostingType == "SPE" && !string.IsNullOrWhiteSpace(hydrated.SpeEnvironment)
                ? $"Shared SPE {hydrated.SpeEnvironment}"
                : "Dedicated";
            store.ServerAlertNotifications.Add(new PlatformNotification
            {
                Id = Guid.NewGuid(),
                RecipientUserId = Guid.Empty,
                SourceApp = "samsync",
                EventType = "samsync.server.health_alert",
                DedupeKey = $"srv-{hydrated.Id}-{eval.MonitorRag}-{now:yyyyMMddHHmm}",
                Title = $"[{eval.MonitorRag}] {hydrated.ServerName} ({scopeLabel}) health alert",
                Message = $"{hydrated.ServerName} moved to {eval.MonitorRag}. Impacts {hydrated.ImpactedAccounts.Count} customer(s).",
                DeepLinkUrl = $"/estate-health?server={hydrated.Id}",
                CreatedAt = now
            });
        }

        return Task.FromResult(new ServerMutationResult(ServerMutationStatus.Success, hydrated));
    }

    public Task<EstateHealthResponse> GetEstateHealthAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var servers = store.Servers.Select(s => HydrateServer(s, now))
            .OrderByDescending(s => ServerMonitorRules.RagRank(s.MonitorRag))
            .ThenBy(s => s.ServerName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var accounts = store.Accounts.Where(a => !a.IsRetired).ToList();
        var speSummaries = ServerMonitorRules.BuildSpeSummaries(servers, accounts);

        var orbitById = OrbitIndicatorReader.ById(store.OrbitIndicatorRows ?? []);
        var tenants = new List<EstateSnowAtlasTenant>();
        var slmTenants = new List<EstateSnowSlmTenant>();
        foreach (var account in accounts)
        {
            var orbit = OrbitIndicatorReader.Map(orbitById(account.Id)).TechnicalHealth;

            var hasAtlasData = store.SnowAtlas?.TryGetValue(account.Id, out _) == true;
            var isAtlasPlatform = account.AllPlatforms().Any(p => string.Equals(p.Platform, "Snow Atlas", StringComparison.OrdinalIgnoreCase));
            if (isAtlasPlatform || hasAtlasData)
            {
                SnowAtlasSummary summary;
                if (store.SnowAtlas is null)
                {
                    summary = new SnowAtlasSummary { Status = SnowAtlasReader.Unavailable };
                }
                else if (store.SnowAtlas.TryGetValue(account.Id, out var entry))
                {
                    var latest = entry.Checks.Where(c => c.SourcePlatform == "SnowAtlas").OrderByDescending(c => c.CheckedAt).FirstOrDefault();
                    summary = SnowAtlasReader.Build(entry.Connections, latest);
                }
                else
                {
                    summary = SnowAtlasReader.Build([], null);
                }

                tenants.Add(ServerMonitorRules.BuildSnowAtlasTenant(account, summary, orbit));
            }

            var hasSlmData = store.SnowSlm?.TryGetValue(account.Id, out _) == true;
            var isSlmPlatform = account.AllPlatforms().Any(p => ServerMonitorRules.IsSlmPlatform(p.Platform));
            if (isSlmPlatform || hasSlmData)
            {
                SnowSlmSummary slmSummary;
                SharedPlatformConnection? matchedConn = null;
                if (store.SnowSlm is null)
                {
                    slmSummary = new SnowSlmSummary { Status = SnowSlmReader.Unavailable };
                }
                else if (store.SnowSlm.TryGetValue(account.Id, out var slmEntry))
                {
                    var latestSlm = slmEntry.Checks.Where(c => c.SourcePlatform == "SnowSLM").OrderByDescending(c => c.CheckedAt).FirstOrDefault();
                    slmSummary = SnowSlmReader.Build(slmEntry.Connections, latestSlm);
                    matchedConn = latestSlm?.ConnectionId is Guid cid
                        ? slmEntry.Connections.FirstOrDefault(c => c.Id == cid)
                        : slmEntry.Connections.OrderByDescending(c => !c.IsSpeShared).ThenByDescending(c => c.IsEnabled).FirstOrDefault();
                }
                else
                {
                    slmSummary = SnowSlmReader.Build([], null);
                }

                slmTenants.Add(ServerMonitorRules.BuildSnowSlmTenant(
                    account,
                    slmSummary,
                    orbit,
                    matchedConn?.IsSpeShared,
                    matchedConn?.TenantOrSiteKey));
            }
        }

        return Task.FromResult(new EstateHealthResponse
        {
            GeneratedAt = now.ToString("O"),
            Servers = servers,
            SpeEnvironments = speSummaries,
            SnowAtlasTenants = tenants.OrderByDescending(t => t.NeedsAttention).ThenBy(t => t.AccountName, StringComparer.OrdinalIgnoreCase).ToList(),
            SnowSlmTenants = slmTenants.OrderByDescending(t => t.NeedsAttention).ThenBy(t => t.AccountName, StringComparer.OrdinalIgnoreCase).ToList()
        });
    }

    private MasterServer HydrateServer(MasterServer s, DateTimeOffset now)
    {
        var hostingType = ServerValidation.NormalizeHostingType(s.HostingType);
        var speEnv = ServerValidation.NormalizeSpeEnvironment(hostingType, s.SpeEnvironment);
        var impactedMap = new Dictionary<string, ServerImpactedAccount>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(s.AccountId))
        {
            var primary = store.Accounts.FirstOrDefault(a => a.Id == s.AccountId && !a.IsRetired);
            if (primary is not null)
            {
                impactedMap[primary.Id] = new ServerImpactedAccount { Id = primary.Id, Name = primary.Name, IsHotCustomer = primary.IsHotCustomer };
            }
        }
        foreach (var lid in s.LinkedAccountIds ?? [])
        {
            var acc = store.Accounts.FirstOrDefault(a => a.Id == lid && !a.IsRetired);
            if (acc is not null)
            {
                impactedMap[acc.Id] = new ServerImpactedAccount { Id = acc.Id, Name = acc.Name, IsHotCustomer = acc.IsHotCustomer };
            }
        }
        if (hostingType == "SPE" && speEnv is not null)
        {
            foreach (var acc in store.Accounts.Where(a => !a.IsRetired && a.IsOnSpe(speEnv)))
            {
                impactedMap[acc.Id] = new ServerImpactedAccount { Id = acc.Id, Name = acc.Name, IsHotCustomer = acc.IsHotCustomer };
            }
        }

        string? monitorRag = s.MonitorRag;
        if (!string.IsNullOrWhiteSpace(s.LastTelemetryAt) && DateTimeOffset.TryParse(s.LastTelemetryAt, out var at))
        {
            monitorRag = ServerMonitorRules.ApplyStaleness(s.MonitorRag, at, now);
        }

        var dto = new MasterServer
        {
            Id = s.Id,
            ServerName = s.ServerName,
            AccountId = s.AccountId,
            AccountName = s.AccountName,
            Owner = s.Owner,
            Purpose = s.Purpose,
            HostingType = hostingType,
            SpeEnvironment = speEnv,
            LinkedAccountIds = s.LinkedAccountIds?.ToList() ?? [],
            ImpactedAccounts = impactedMap.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            ApplicationVersion = s.ApplicationVersion,
            OperatingSystem = s.OperatingSystem,
            CpuSpec = s.CpuSpec,
            RamGb = s.RamGb,
            DiskStorageSummary = s.DiskStorageSummary,
            BackupMethod = s.BackupMethod,
            BackupFrequency = s.BackupFrequency,
            BackupRetentionPeriod = s.BackupRetentionPeriod,
            HardwareSpecStatus = s.HardwareSpecStatus,
            HardwareSpecComment = s.HardwareSpecComment,
            ApplicationVersionStatus = s.ApplicationVersionStatus,
            ApplicationVersionComment = s.ApplicationVersionComment,
            CpuUsagePercent = s.CpuUsagePercent,
            RamUsageGb = s.RamUsageGb,
            Drives = s.Drives,
            Services = s.Services,
            Automations = s.Automations,
            LastTelemetryAt = s.LastTelemetryAt,
            MonitorRag = monitorRag,
            Folders = s.Folders,
            Database = s.Database,
            CreatedAt = s.CreatedAt,
            CreatedByName = s.CreatedByName,
            LastRejectedAt = s.LastRejectedAt,
            LastRejectedReason = s.LastRejectedReason
        };
        dto.ActiveIssues = ServerMonitorRules.DescribeIssues(dto, now);
        return dto;
    }

    public async Task<IReadOnlyList<AccountContact>> GetAccountContactsAsync(string accountId, CancellationToken ct = default)
        => (await GetContactsAsync(ct)).Where(c => c.AccountId == accountId).ToList();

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
        foreach (var c in store.Contacts)
            c.LastSpokeTo = store.Activities.Where(a => a.ContactIds.Contains(c.Id)).Select(a => a.Date).DefaultIfEmpty(string.Empty).Max(StringComparer.Ordinal)!;
        return Task.FromResult<IReadOnlyList<AccountContact>>(store.Contacts);
    }

    public Task<bool> RemoveContactAsync(string id, string? reason, string actorEmail, CancellationToken ct = default)
    {
        if (store.Contacts.RemoveAll(c => c.Id == id) == 0) return Task.FromResult(false);
        foreach (var c in store.Contacts.Where(c => c.ReportsToContactId == id)) c.ReportsToContactId = string.Empty;
        return Task.FromResult(true);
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
        product.Source = null;
        product.EndedAt = null;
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
        updated.Source = existing.Source;
        updated.EndedAt = existing.EndedAt;
        store.AccountProducts[idx] = updated;
        return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.Success, updated));
    }

    public Task<AccountProductMutationResult> EndAccountProductAsync(string id, string actorEmail, CancellationToken ct = default)
    {
        if (store.AccountProducts.Find(p => p.Id == id) is not { } product) return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.NotFound));
        product.EndedAt = DateTimeOffset.UtcNow.ToString("o");
        return Task.FromResult(new AccountProductMutationResult(AccountItemMutationStatus.Success, product));
    }

    public Task<SupportCase?> GetCaseAsync(string id, CancellationToken ct = default)
        => Task.FromResult(store.Cases.FirstOrDefault(c => c.Id == id));

    public Task<IReadOnlyList<SupportCase>> GetCasesAsync(int? closedSinceDays = null, string? accountId = null, CancellationToken ct = default)
    {
        // Demo data has no closed date, so the last update (or the opened date) stands in for it. Both are ISO, so they sort as text.
        var cutoff = closedSinceDays is { } days ? LondonClock.Today().AddDays(-days).ToString("yyyy-MM-dd") : null;
        return Task.FromResult<IReadOnlyList<SupportCase>>(store.Cases
            .Where(c => string.IsNullOrEmpty(accountId) || c.AccountId == accountId)
            .Where(c => cutoff is null || c.IsActive
                || string.CompareOrdinal(string.IsNullOrEmpty(c.LastUpdatedAt) ? c.OpenedAt : c.LastUpdatedAt, cutoff) >= 0)
            .ToList());
    }

    public Task<ServiceNowPreviewResult> RaiseCaseInServiceNowAsync(string id, CancellationToken ct = default)
        => Task.FromResult(new ServiceNowPreviewResult(409, "ServiceNow previews need the database."));

    public Task<bool> IsAiPausedAsync(CancellationToken ct = default) => Task.FromResult(false);

    public Task<SummaryRequestResult> RequestCaseSummaryAsync(string id, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(new SummaryRequestResult(409, "AI summaries need the database."));

    public Task<SummaryRequestResult> SetVendorCaseLinkAsync(string id, string otherId, bool linked, string actorEmail, CancellationToken ct = default)
        => Task.FromResult(new SummaryRequestResult(409, "Linking cases needs the database."));

    public Task<SupportCase> CreateCaseAsync(SupportCase supportCase, string actorEmail, CancellationToken ct = default)
    {
        supportCase.Id = string.IsNullOrWhiteSpace(supportCase.Id) ? $"cas-{Guid.NewGuid():N}"[..12] : supportCase.Id;
        if (string.IsNullOrWhiteSpace(supportCase.CaseNumber))
        {
            supportCase.CaseNumber = $"CS-{LondonClock.Today():yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
        }
        if (string.IsNullOrWhiteSpace(supportCase.OpenedAt))
        {
            supportCase.OpenedAt = LondonClock.Today().ToString("yyyy-MM-dd");
        }
        // ServiceNow details only come from the ServiceNow sync (CaseRules).
        supportCase.CaseSource = CaseRules.Internal;
        supportCase.RaisedVia = supportCase.IsVendorCase ? CaseOrigin.Vendor : CaseOrigin.SamSync;
        supportCase.IsActive = SharedCase.ActiveFor(supportCase.State, supportCase.IsActive);
        supportCase.ServiceNowId = string.Empty;
        supportCase.UpdatedOnSn = string.Empty;
        supportCase.LastUpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        (supportCase.AssignedUserId, supportCase.AssignedUser) = Person(supportCase.AssignedUserId, null, null, null);
        supportCase.AssignedUserId = NullIfEmpty(supportCase.AssignedUserId);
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
        updated.RaisedVia = existing.RaisedVia;
        updated.IsActive = SharedCase.ActiveFor(updated.State, updated.IsActive);
        updated.ServiceNowId = existing.ServiceNowId;
        updated.UpdatedOnSn = existing.UpdatedOnSn;
        updated.CustomerReference = existing.CustomerReference;
        updated.ConsultancyProjectId = existing.ConsultancyProjectId;
        updated.Description ??= existing.Description;
        (updated.AssignedUserId, updated.AssignedUser) = Person(updated.AssignedUserId, null, null, null);
        updated.AssignedUserId = NullIfEmpty(updated.AssignedUserId);
        updated.ClosedAt = updated.State is "Closed" or "Resolved"
            ? (string.IsNullOrEmpty(existing.ClosedAt) ? LondonClock.Today().ToString("yyyy-MM-dd") : existing.ClosedAt)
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
        var today = LondonClock.Today().ToString("yyyy-MM-dd");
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

    private static bool CanMutateReport(SamCustomReport report, Guid? actorUserId, bool isElevated)
    {
        var isOwner = actorUserId.HasValue && report.CreatedByUserId == actorUserId.Value;
        if (string.Equals(report.Visibility, "Personal", StringComparison.OrdinalIgnoreCase))
            return isOwner;
        return isOwner || isElevated;
    }

    private static CustomReportDto ToCustomReportDto(SamCustomReport r, Guid? actorUserId, bool isElevated) => new()
    {
        Id = r.Id.ToString(),
        Name = r.Name,
        Description = r.Description,
        Visibility = r.Visibility,
        PagesJson = r.PagesJson,
        CreatedByUserId = r.CreatedByUserId?.ToString(),
        CreatedByName = r.CreatedByName,
        UpdatedByName = r.UpdatedByName,
        CreatedAt = r.CreatedAt.ToString("O"),
        UpdatedAt = r.UpdatedAt.ToString("O"),
        CanEdit = CanMutateReport(r, actorUserId, isElevated)
    };

    private static Guid? ResolveInMemoryActorId(Guid? actorUserId, string actorEmail)
    {
        if (actorUserId.HasValue) return actorUserId;
        if (string.IsNullOrWhiteSpace(actorEmail)) return null;
        var hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(actorEmail.Trim().ToLowerInvariant()));
        return new Guid(hash[..16]);
    }

    public Task<IReadOnlyList<CustomReportDto>> GetCustomReportsAsync(Guid? actorUserId, string actorEmail, bool isElevated, CancellationToken ct = default)
    {
        var resolvedUserId = ResolveInMemoryActorId(actorUserId, actorEmail);
        var list = store.CustomReports
            .Where(r => r.ArchivedAt is null)
            .Where(r => string.Equals(r.Visibility, "Shared", StringComparison.OrdinalIgnoreCase)
                || (resolvedUserId.HasValue && r.CreatedByUserId == resolvedUserId.Value))
            .OrderByDescending(r => r.UpdatedAt)
            .Select(r => ToCustomReportDto(r, resolvedUserId, isElevated))
            .ToList();
        return Task.FromResult<IReadOnlyList<CustomReportDto>>(list);
    }

    public Task<CustomReportDto> CreateCustomReportAsync(SaveCustomReportRequest req, Guid? actorUserId, string actorEmail, string actorName, CancellationToken ct = default)
    {
        var resolvedUserId = ResolveInMemoryActorId(actorUserId, actorEmail);
        var now = DateTimeOffset.UtcNow;
        var entity = new SamCustomReport
        {
            Id = Guid.NewGuid(),
            Name = req.Name.Trim(),
            Description = req.Description?.Trim() ?? string.Empty,
            Visibility = string.Equals(req.Visibility?.Trim(), "Personal", StringComparison.OrdinalIgnoreCase) ? "Personal" : "Shared",
            PagesJson = string.IsNullOrWhiteSpace(req.PagesJson) ? "[]" : req.PagesJson.Trim(),
            CreatedByUserId = resolvedUserId,
            CreatedByName = actorName,
            UpdatedByUserId = resolvedUserId,
            UpdatedByName = actorName,
            CreatedAt = now,
            UpdatedAt = now
        };
        store.CustomReports.Insert(0, entity);
        return Task.FromResult(ToCustomReportDto(entity, resolvedUserId, true));
    }

    public Task<CustomReportMutationResult> UpdateCustomReportAsync(string id, SaveCustomReportRequest req, Guid? actorUserId, string actorEmail, string actorName, bool isElevated, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rid)) return Task.FromResult(new CustomReportMutationResult(CustomReportMutationStatus.NotFound));
        var entity = store.CustomReports.FirstOrDefault(r => r.Id == rid && r.ArchivedAt is null);
        if (entity is null) return Task.FromResult(new CustomReportMutationResult(CustomReportMutationStatus.NotFound));
        var resolvedUserId = ResolveInMemoryActorId(actorUserId, actorEmail);
        if (!CanMutateReport(entity, resolvedUserId, isElevated))
            return Task.FromResult(new CustomReportMutationResult(CustomReportMutationStatus.Forbidden));

        entity.Name = req.Name.Trim();
        entity.Description = req.Description?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(req.Visibility))
        {
            entity.Visibility = string.Equals(req.Visibility.Trim(), "Personal", StringComparison.OrdinalIgnoreCase) ? "Personal" : "Shared";
        }
        entity.PagesJson = string.IsNullOrWhiteSpace(req.PagesJson) ? "[]" : req.PagesJson.Trim();
        entity.UpdatedByUserId = resolvedUserId;
        entity.UpdatedByName = actorName;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        return Task.FromResult(new CustomReportMutationResult(CustomReportMutationStatus.Success, ToCustomReportDto(entity, resolvedUserId, isElevated)));
    }

    public Task<CustomReportMutationStatus> DeleteCustomReportAsync(string id, Guid? actorUserId, string actorEmail, bool isElevated, CancellationToken ct = default)
    {
        if (!Guid.TryParse(id, out var rid)) return Task.FromResult(CustomReportMutationStatus.NotFound);
        var entity = store.CustomReports.FirstOrDefault(r => r.Id == rid && r.ArchivedAt is null);
        if (entity is null) return Task.FromResult(CustomReportMutationStatus.NotFound);
        var resolvedUserId = ResolveInMemoryActorId(actorUserId, actorEmail);
        if (!CanMutateReport(entity, resolvedUserId, isElevated))
            return Task.FromResult(CustomReportMutationStatus.Forbidden);
        entity.ArchivedAt = DateTimeOffset.UtcNow;
        return Task.FromResult(CustomReportMutationStatus.Success);
    }

    public Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AppUser>>(store.Users);

    // Unknown here, so the app falls back to revalidating every list
    public Task<IReadOnlyDictionary<string, long>?> GetDataVersionsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<string, long>?>(null);

    public Task<IReadOnlyList<TimelineNote>> GetNotesAsync(string? entityType, IReadOnlyCollection<string>? entityIds, CancellationToken ct = default)
    {
        IEnumerable<TimelineNote> query = store.Notes;
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(n => n.EntityType == entityType);
        if (entityIds is not null) query = query.Where(n => entityIds.Contains(n.EntityId));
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
        (activity.FollowUpOwnerUserId, activity.FollowUpOwner) = Person(activity.FollowUpOwnerUserId, null, null, null);
        activity.FollowUpOwnerUserId = NullIfEmpty(activity.FollowUpOwnerUserId);
        activity.FollowUpOwner = NullIfEmpty(activity.FollowUpOwner);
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
        activity.CaseId = current.CaseId;
        activity.ConsultancyProjectId = current.ConsultancyProjectId;
        (activity.FollowUpOwnerUserId, activity.FollowUpOwner) = Person(activity.FollowUpOwnerUserId, activity.FollowUpOwner, current.FollowUpOwnerUserId, current.FollowUpOwner);
        activity.FollowUpOwnerUserId = NullIfEmpty(activity.FollowUpOwnerUserId);
        activity.FollowUpOwner = NullIfEmpty(activity.FollowUpOwner);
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

    public Task<(int Unread, string? LatestId)> GetNotificationStateAsync(Guid? recipientUserId, CancellationToken ct = default)
        => Task.FromResult((_notifications.Count(n => !n.IsRead), _notifications.FirstOrDefault()?.Id));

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
        _preferences = preferences with { MutedTypes = preferences.MutedTypes ?? _preferences.MutedTypes };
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
