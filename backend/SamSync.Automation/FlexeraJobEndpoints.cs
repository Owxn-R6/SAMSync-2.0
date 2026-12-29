using System.Security.Cryptography;
using System.Text;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.Automation;

/// <summary>
/// Issue #666: the only two things the Flexera case job may do, with its own key (FLEXERA_JOB_KEY, header X-Job-Key):
/// read the FlexeraCommunity sign-in and send cases. The shared internal key doesn't open them, and the job's key opens
/// nothing else. No key set: both answer 401.
/// </summary>
public static class FlexeraJobEndpoints
{
    public const string Prefix = "/api/flexera-job";
    public const string KeySetting = "FLEXERA_JOB_KEY";
    public const string KeyHeader = "X-Job-Key";

    public static void MapFlexeraJob(this WebApplication app)
    {
        var key = app.Configuration[KeySetting]?.Trim();
        var expected = string.IsNullOrEmpty(key) ? null : Encoding.UTF8.GetBytes(key);
        // Middleware, not an endpoint filter: a caller without the key is refused before its body is read
        app.UseWhen(c => c.Request.Path.StartsWithSegments(Prefix), branch => branch.Use((context, next) =>
        {
            var provided = Encoding.UTF8.GetBytes(context.Request.Headers[KeyHeader].FirstOrDefault() ?? "");
            if (expected is not null && CryptographicOperations.FixedTimeEquals(provided, expected)) return next(context);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }));
        var group = app.MapGroup(Prefix);

        group.MapGet("/sign-in", async (Guid? connectionId, IServiceProvider sp, CancellationToken ct) =>
        {
            await using var scope = sp.CreateAsyncScope();
            try
            {
                var (signIn, error) = await FlexeraCommunitySignIn.FindAsync(scope.ServiceProvider, connectionId, ct);
                return error is not null ? Results.Json(new { error }, statusCode: StatusCodes.Status409Conflict)
                    : signIn is null ? Results.NoContent()
                    : Results.Ok(signIn);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // The type only: a database or key error's text can hold connection details
                return Results.Json(new { error = $"Couldn't read the Flexera Community connection: {ex.GetType().Name}." },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        group.MapPost("/cases", async (PushedRecordsRequest body, ConnectorSyncWorker worker, CancellationToken ct) =>
        {
            // The job chooses which connection and what was read, never the platform or dataset
            var res = await worker.IngestPushedAsync(body with
            {
                PlatformType = FlexeraCommunityConnectorAdapter.Platform,
                DatasetKey = "cases",
                TriggeredBy = "FlexeraCaseJob",
            }, ct);
            return res.StatusCode == StatusCodes.Status200OK
                ? Results.Ok(res.Result)
                : Results.Json(new { error = res.Error }, statusCode: res.StatusCode);
        });
    }
}
