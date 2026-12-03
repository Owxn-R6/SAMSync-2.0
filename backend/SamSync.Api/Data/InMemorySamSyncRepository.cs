using SamSync.Api.Models;

namespace SamSync.Api.Data;

public sealed class InMemorySamSyncRepository(InMemoryStore store) : ISamSyncRepository
{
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
        return Task.FromResult(account);
    }

    public Task<Account?> UpdateAccountAsync(string id, Account updated, string actorEmail, CancellationToken ct = default)
    {
        var idx = store.Accounts.FindIndex(a => a.Id == id);
        if (idx < 0) return Task.FromResult<Account?>(null);
        updated.Id = id;
        store.Accounts[idx] = updated;
        return Task.FromResult<Account?>(updated);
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

    public Task<IReadOnlyList<ConsultancyTask>> GetTasksAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ConsultancyTask>>(store.Tasks);

    public Task<IReadOnlyList<SamDocument>> GetDocumentsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SamDocument>>(store.Documents);

    public Task<IReadOnlyList<MasterServer>> GetServersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<MasterServer>>(store.Servers);

    public Task<IReadOnlyList<SupportCase>> GetCasesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SupportCase>>(store.Cases);

    public Task<IReadOnlyList<ServiceNowAccountMapping>> GetMappingsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ServiceNowAccountMapping>>(store.Mappings);

    public Task<IReadOnlyList<BugReport>> GetBugsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<BugReport>>(store.Bugs);

    public Task<BugReport> CreateBugAsync(BugReport bug, string actorEmail, CancellationToken ct = default)
    {
        bug.Id = string.IsNullOrWhiteSpace(bug.Id) ? $"bug-{Guid.NewGuid():N}"[..12] : bug.Id;
        store.Bugs.Insert(0, bug);
        return Task.FromResult(bug);
    }

    public Task<IReadOnlyList<FeatureRequest>> GetFeaturesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<FeatureRequest>>(store.Features);

    public Task<FeatureRequest> CreateFeatureAsync(FeatureRequest feature, string actorEmail, CancellationToken ct = default)
    {
        feature.Id = string.IsNullOrWhiteSpace(feature.Id) ? $"ftr-{Guid.NewGuid():N}"[..12] : feature.Id;
        store.Features.Insert(0, feature);
        return Task.FromResult(feature);
    }

    public Task<IReadOnlyList<AppUser>> GetUsersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<AppUser>>(store.Users);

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
        store.Notes.Insert(0, note);
        return Task.FromResult(note);
    }

    public Task<bool> DeleteNoteAsync(string id, CancellationToken ct = default)
        => Task.FromResult(store.Notes.RemoveAll(n => n.Id == id) > 0);

    public Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<NotificationDto>>(_notifications);

    public Task<bool> MarkNotificationReadAsync(string id, CancellationToken ct = default)
    {
        var item = _notifications.FirstOrDefault(n => n.Id == id);
        if (item is null) return Task.FromResult(false);
        item.IsRead = true;
        return Task.FromResult(true);
    }
}
