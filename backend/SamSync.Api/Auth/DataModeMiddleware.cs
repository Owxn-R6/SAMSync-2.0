using System.Security.Claims;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Auth;

/// <summary>
/// Issue #784: what server monitors call. Their own sign-in (an API client) always works on live, whatever the switch
/// says. A person calling the same route follows the switch.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AlwaysLiveDataAttribute : Attribute;

/// <summary>
/// Issue #140: decides, for each request, whether customer data comes from the live or the demo database.
/// Runs after authentication (which always reads users from live). If the mode can't be read, or demo is on without a
/// demo database, the request gets 503: it never falls back to live data.
/// Does nothing when demo mode isn't wired up (in-memory runs and tests that register their own database).
/// </summary>
public sealed class DataModeMiddleware(RequestDelegate next, ILogger<DataModeMiddleware> logger)
{
    public const string Header = "X-SamSync-Data-Mode";
    private static readonly TimeSpan MirrorEvery = TimeSpan.FromMinutes(5);
    private static readonly SemaphoreSlim MirrorGate = new(1, 1);
    private static DateTimeOffset _lastMirror = DateTimeOffset.MinValue;

    public async Task InvokeAsync(HttpContext context)
    {
        var reader = context.RequestServices.GetService<DataModeReader>();
        if (reader is null)
        {
            await next(context);
            return;
        }

        if (context.GetEndpoint()?.Metadata.GetMetadata<AlwaysLiveDataAttribute>() is not null
            && context.User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient))
        {
            context.RequestServices.GetRequiredService<ActiveDataMode>().Set(DataModes.Live);
            await next(context);
            return;
        }

        try
        {
            var mode = await reader.GetAsync(context.RequestAborted);
            context.RequestServices.GetRequiredService<ActiveDataMode>().Set(mode);
            context.Response.Headers[Header] = mode;
            if (mode == DataModes.Demo && context.User.Identity?.IsAuthenticated == true)
                await MirrorUsersIfDueAsync(context, context.User);
            await next(context);
        }
        catch (DataModeUnavailableException ex) when (!context.Response.HasStarted)
        {
            logger.LogError("Data mode unavailable, refusing request: {Reason}", ex.Message);
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "Sync can't tell whether it should show live or demo data right now, so it's showing neither. Try again shortly or ask an admin.",
                code = "data_mode_unavailable",
            });
        }
    }

    // Demo rows reference staff (owners, assignees, authors) and reference data (products, templates, lookups, calendar
    // rules) by foreign key, so the demo database keeps a copy of both (issue #319).
    private async Task MirrorUsersIfDueAsync(HttpContext context, ClaimsPrincipal user)
    {
        if (DateTimeOffset.UtcNow - _lastMirror < MirrorEvery) return;
        if (!await MirrorGate.WaitAsync(0)) return;
        try
        {
            var live = context.RequestServices.GetLiveSamSyncDb();
            var demo = context.RequestServices.GetService<SamSyncDbContext>();
            if (live is null || demo is null || ReferenceEquals(live, demo)) return;
            var changed = await DemoUserMirror.SyncAsync(live, demo, context.RequestAborted);
            if (changed > 0) logger.LogInformation("Copied {Count} staff record(s) to the demo database.", changed);
            var reference = await DemoReferenceMirror.SyncAsync(live, demo, context.RequestAborted);
            if (reference > 0) logger.LogInformation("Copied {Count} reference record(s) to the demo database.", reference);
            _lastMirror = DateTimeOffset.UtcNow;
        }
        catch (Exception ex) when (ex is not DataModeUnavailableException and not OperationCanceledException)
        {
            // The demo pages still work; a brand-new user may just not appear as an owner until the next copy.
            logger.LogWarning(ex, "Copying staff and reference data to the demo database failed for {User}.", user.Identity?.Name);
        }
        finally
        {
            MirrorGate.Release();
        }
    }
}
