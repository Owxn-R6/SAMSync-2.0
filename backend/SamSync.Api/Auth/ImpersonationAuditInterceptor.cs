using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Auth;

/// <summary>
/// Issue #13: while an Admin impersonates someone, the session's NameIdentifier is the impersonated user, so every
/// audit row would blame them. Just before a save, this puts the real Admin back in shared.audit_log.actor_user_id
/// and records the impersonated user in diff_json as impersonatedUserId. It covers every audit write in SAMSync.Api
/// without each controller having to remember.
/// </summary>
public sealed class ImpersonationAuditInterceptor(IHttpContextAccessor httpContextAccessor) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (context is null || user is null) return;

        if (!Guid.TryParse(user.FindFirstValue(SignedCookieAuthHandler.ImpersonatedByUserIdClaim), out var adminId)) return;
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var impersonatedId)) return;

        foreach (var entry in context.ChangeTracker.Entries<SharedAuditLog>())
        {
            if (entry.State != EntityState.Added) continue;
            var log = entry.Entity;
            if (log.ActorUserId != impersonatedId) continue;

            log.ActorUserId = adminId;
            log.DiffJson = AddImpersonatedUser(log.DiffJson, impersonatedId);
        }
    }

    internal static string AddImpersonatedUser(string diffJson, Guid impersonatedId)
    {
        JsonObject obj;
        try
        {
            obj = JsonNode.Parse(string.IsNullOrWhiteSpace(diffJson) ? "{}" : diffJson) as JsonObject
                  ?? new JsonObject { ["diff"] = JsonNode.Parse(diffJson) };
        }
        catch (System.Text.Json.JsonException)
        {
            obj = new JsonObject { ["diff"] = diffJson };
        }

        obj["impersonatedUserId"] = impersonatedId.ToString();
        return obj.ToJsonString();
    }
}
