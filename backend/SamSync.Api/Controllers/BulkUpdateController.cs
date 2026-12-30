using SamSyncOrbit.SharedData;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSync.Api.Models;

namespace SamSync.Api.Controllers;

public sealed record BulkUpdateRequest(string? RecordType, IReadOnlyList<string>? Ids, Dictionary<string, JsonElement>? Changes);

public sealed record BulkUpdateFailure(string Id, string Name, IReadOnlyList<string> Errors);

/// <summary>
/// Issue #403: set the same fields on many records from a list page. Each record goes through the single edit's validation
/// and repository write, all in one transaction, so either every record changes or none does. Follows the data mode
/// like any other write, because the repository's database already does.
/// </summary>
[ApiController]
[Route("api/bulk-update")]
[Authorize(Policy = AuthorizationPolicies.BulkData)]
[SowRefusals]
public sealed class BulkUpdateController(ISamSyncRepository repo) : ControllerBase
{
    public const int MaxRecords = 500;

    /// <summary>The fields each record type can change in bulk, by their JSON names. KEEP IN STEP with frontend/src/data/bulkFields.ts.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> AllowedFields = new Dictionary<string, string[]>
    {
        ["accounts"] = ["platform", "platformLocation", "billingSchedule", "accountManager", "itxmSpecialist"],
        ["contacts"] = ["accountPermission", "stakeholderRole", "influence"],
        ["consultancy"] = ["status", "workType", "chargeable", "invoiced"],
        ["cases"] = ["state", "priority", "assignedUserId"],
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpPost]
    public async Task<IActionResult> Update([FromBody] BulkUpdateRequest request, CancellationToken ct)
    {
        if (request.RecordType is not { } type || !AllowedFields.TryGetValue(type, out var allowed))
            return BadRequest(new { error = "Unknown record type." });
        var ids = (request.Ids ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct().ToList();
        if (ids.Count == 0 || ids.Count > MaxRecords) return BadRequest(new { error = $"Pick between 1 and {MaxRecords} records." });
        if (request.Changes is not { Count: > 0 } changes) return BadRequest(new { error = "Pick at least one field to change." });
        if (changes.Keys.Any(k => k is "isManagedService" or "managedServiceType"))
            return BadRequest(new { error = AccountsController.ManagedServiceFollowsProduct });
        if (changes.Keys.FirstOrDefault(k => !allowed.Contains(k)) is { } notAllowed)
            return BadRequest(new { error = $"{notAllowed} can't be changed in bulk." });
        if (changes.Any(c => c.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Array))
            return BadRequest(new { error = "Each field needs a plain value." });

        var actor = User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
        var failures = new List<BulkUpdateFailure>();
        var syncOwned = false;
        var writes = new List<(string Id, object Diff, Func<Task<bool>> Write)>();

        // Builds each record as the edit form would send it, checks it with the single edit's rules and queues its write.
        void Plan<T>(IEnumerable<T> all, Func<T, string> idOf, Func<T, string> nameOf, Func<T, T, IEnumerable<string>> validate, Func<string, T, Task<bool>> update)
        {
            var byId = all.ToDictionary(idOf);
            foreach (var id in ids)
            {
                if (!byId.TryGetValue(id, out var existing))
                {
                    failures.Add(new BulkUpdateFailure(id, string.Empty, ["Not found. It may have been deleted."]));
                    continue;
                }
                var before = JsonSerializer.SerializeToNode(existing, Json)!.AsObject();
                var after = before.DeepClone().AsObject();
                foreach (var (field, value) in changes) after[field] = JsonNode.Parse(value.GetRawText());
                var updated = after.Deserialize<T>(Json)!;
                var errors = validate(updated, existing).ToList();
                if (errors.Count > 0) failures.Add(new BulkUpdateFailure(id, nameOf(existing), errors));
                else writes.Add((id, new { from = changes.Keys.ToDictionary(k => k, k => before[k]?.DeepClone()), to = changes }, () => update(id, updated)));
            }
        }

        var lists = await repo.GetOptionListsAsync(ct);
        try
        {
            switch (type)
            {
                case "accounts":
                    var people = await repo.GetUsersAsync(ct);
                    Plan(await repo.GetAccountsAsync(ct), a => a.Id, a => a.Name,
                        (u, e) => AccountFieldOptions.Validate(u, e, people, lists).SelectMany(x => x.Value),
                        async (id, u) => await repo.UpdateAccountAsync(id, u, actor, ct) is not null);
                    break;
                case "contacts":
                    Plan(await repo.GetContactsAsync(ct), c => c.Id, c => c.FullName,
                        (u, e) => AccountItemValidation.ValidateContact(u, e.AccountPermission) is { } error ? [error] : [],
                        async (id, u) => (await repo.UpdateContactAsync(id, u, actor, ct)).Status == AccountItemMutationStatus.Success);
                    break;
                case "consultancy":
                    // Bulk data is Admin only, and Admins see the finance figures, so they go back unchanged.
                    Plan(await repo.GetProjectsAsync(ct), p => p.Id, p => p.ProjectName,
                        (u, e) => AccountFieldOptions.ValidateProject(u, e).SelectMany(x => x.Value),
                        async (id, u) => await repo.UpdateProjectAsync(id, u, actor, ct) is not null);
                    break;
                case "cases":
                    var users = await repo.GetUsersAsync(ct);
                    Plan(await repo.GetCasesAsync(null, null, ct), c => c.Id, c => c.CaseNumber,
                        (u, e) =>
                        {
                            var synced = CaseRules.SyncOwnedChange(e, u);
                            syncOwned |= synced is not null;
                            return new[] { synced, CasesController.ValidateUpdate(u) }.OfType<string>()
                                .Concat(AccountFieldOptions.AssigneeErrors(nameof(SupportCase.AssignedUserId), u.AssignedUserId, e.AssignedUserId, users, TeamWork.Cases).SelectMany(x => x.Value));
                        },
                        async (id, u) => await repo.UpdateCaseAsync(id, u, actor, ct) is not null);
                    break;
            }
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "A value doesn't fit its field." });
        }

        // All or nothing: one bad record and nothing is written.
        if (syncOwned) return BadRequest(new { error = "Some of these fields are managed by a sync and can't be changed here.", failures });
        if (failures.Count > 0) return UnprocessableEntity(new { failures });

        string? lost = null;
        var saved = await repo.InTransactionAsync(async () =>
        {
            foreach (var (id, diff, write) in writes)
            {
                if (!await write())
                {
                    lost = id;
                    return false;
                }
                await repo.AuditBulkUpdateAsync(type, id, diff, actor, ct);
            }
            return true;
        }, ct);

        return saved
            ? Ok(new { updated = writes.Count })
            : Conflict(new { failures = new[] { new BulkUpdateFailure(lost!, string.Empty, ["It was removed while saving, so nothing was saved."]) } });
    }
}
