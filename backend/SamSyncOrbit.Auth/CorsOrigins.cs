using Microsoft.Extensions.Configuration;

namespace SamSyncOrbit.Auth;

/// <summary>
/// The other sites allowed to call an API from a browser (CORS_ORIGINS, comma-separated). In Azure the site is served from the
/// API's own address, so none are allowed unless set. Only a developer's PC defaults to its Vite dev server.
/// </summary>
public static class CorsOrigins
{
    public const string Setting = "CORS_ORIGINS";

    public static string[] From(IConfiguration config, string localDevOrigin)
    {
        var configured = config[Setting];
        if (configured is null && string.IsNullOrEmpty(config["CONTAINER_APP_NAME"])) configured = localDevOrigin;
        return (configured ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
