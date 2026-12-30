using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;

namespace Admin.Api.Auth;

/// <summary>
/// Issue #784: what reaches real customer data answers 423 unless an Admin has unlocked live. Anything but a readable
/// 'live' is locked. A resource filter, so it refuses before the request body is read.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class LiveDataOnlyAttribute : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (await IsLockedAsync(context.HttpContext.RequestServices, context.HttpContext.RequestAborted))
            context.Result = Refused();
        else
            await next();
    }

    public static ObjectResult Refused() => new(new { error = "Live data is locked. Unlock it in Settings first.", code = "live_locked" })
    {
        StatusCode = StatusCodes.Status423Locked,
    };

    public static async Task<bool> IsLockedAsync(IServiceProvider services, CancellationToken ct)
    {
        try
        {
            // No database at all is the local sample-data console (Program.cs refuses that anywhere else): nothing real to lock
            if (services.GetService<SamSyncDbContext>() is not { } db) return false;
            var mode = await db.AppSettings.AsNoTracking().Where(s => s.Key == DataModes.SettingKey).Select(s => s.Value).FirstOrDefaultAsync(ct);
            return mode != DataModes.Live;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetRequiredService<ILogger<LiveDataOnlyAttribute>>().LogError(ex, "The data mode couldn't be read, so live data stays locked.");
            return true;
        }
    }
}
