using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace SamSyncOrbit.Auth;

/// <summary>
/// Service-to-service calls into the internal services (Notifications, Automation) carry <c>X-Internal-Key</c>, which must
/// match INTERNAL_SERVICE_KEY. Everything but /health answers 401 without it.
/// </summary>
public static class InternalKey
{
    public const string HeaderName = "X-Internal-Key";
    public const string Setting = "INTERNAL_SERVICE_KEY";

    public static IApplicationBuilder UseInternalKey(this IApplicationBuilder app, IConfiguration configuration)
    {
        var expectedInternalKey = configuration[Setting]?.Trim();
        // Azure Container Apps sets CONTAINER_APP_NAME. There, no key would leave every endpoint open to the rest of the environment.
        if (string.IsNullOrEmpty(expectedInternalKey) && !string.IsNullOrEmpty(configuration["CONTAINER_APP_NAME"]))
        {
            throw new InvalidOperationException("INTERNAL_SERVICE_KEY must be set when running in Azure.");
        }

        if (string.IsNullOrEmpty(expectedInternalKey))
        {
            return app;
        }

        var expectedKeyBytes = Encoding.UTF8.GetBytes(expectedInternalKey);
        return app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase) || Matches(ctx.Request, expectedKeyBytes))
            {
                await next();
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        });
    }

    public static bool Matches(HttpRequest request, byte[] expectedKeyBytes)
    {
        var provided = request.Headers[HeaderName].FirstOrDefault();
        if (string.IsNullOrEmpty(provided))
        {
            return false;
        }

        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return providedBytes.Length == expectedKeyBytes.Length &&
               CryptographicOperations.FixedTimeEquals(providedBytes, expectedKeyBytes);
    }
}
