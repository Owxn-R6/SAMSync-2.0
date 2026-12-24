using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace SamSyncOrbit.Auth;

/// <summary>
/// Issue #38: the probes Azure Container Apps calls. <c>/health/live</c> says the process answers and never touches the
/// database, so a database blip doesn't restart every app. <c>/health/ready</c> also checks the live database can be
/// reached. Both answer before sign-in, the internal key and the data mode, and say only "up" or "down".
/// </summary>
public static class HealthProbes
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    // Short enough that a stuck database fails the probe (timeout 10 seconds in infra/main.bicep) instead of hanging it.
    private static readonly TimeSpan DatabaseTimeout = TimeSpan.FromSeconds(3);

    public static IApplicationBuilder UseHealthProbes(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var path = ctx.Request.Path;
        if (path.Equals(LivePath, StringComparison.OrdinalIgnoreCase))
        {
            await Say(ctx, up: true);
            return;
        }

        if (path.Equals(ReadyPath, StringComparison.OrdinalIgnoreCase))
        {
            await Say(ctx, await DatabaseReachableAsync(ctx));
            return;
        }

        await next(ctx);
    });

    private static async Task<bool> DatabaseReachableAsync(HttpContext ctx)
    {
        // No database configured (local demo mode) means nothing to wait for.
        if (ctx.RequestServices.GetLivePlatformDb() is not { } db) return true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeout.CancelAfter(DatabaseTimeout);
        try
        {
            return await db.Database.CanConnectAsync(timeout.Token);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Task Say(HttpContext ctx, bool up)
    {
        ctx.Response.StatusCode = up ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        return ctx.Response.WriteAsync(up ? "up" : "down");
    }
}
