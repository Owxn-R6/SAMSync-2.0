namespace SamSyncOrbit.Connectors.Catalog;

/// <summary>
/// The only addresses a Snow Atlas connection may use. A connection names a region, never a free-typed URL,
/// so a customer's client secret can only ever be sent to Snow Atlas itself (or to ORBIT's made-up one, which never leaves the process).
/// KEEP IN STEP: Regions in orbit/src/Orbit.Core/OrbitStore.cs, REGIONS in orbit/web/northstar/pages/sources/snow-atlas-connection.js
/// and SNOW_ATLAS_REGIONS in admin-frontend/src/pages/snowAtlas.ts.
/// </summary>
public static class SnowAtlasRegions
{
    /// <summary>The made-up Snow Atlas (orbit/src/Orbit.Core/MadeUpAtlas.cs). ".invalid" can never resolve on the internet.</summary>
    public const string DemoRegion = "demo";
    public const string DemoBaseUrl = "https://made-up-atlas.invalid";

    public static readonly IReadOnlyList<string> Regions = ["westeurope", "uksouth", "eastus2", "australiasoutheast"];

    public static string BaseUrlFor(string region)
        => string.Equals(region, DemoRegion, StringComparison.Ordinal)
            ? DemoBaseUrl
            : $"https://{region}.snowsoftware.io";

    /// <summary>Works out the region from a connection's base URL. False when the URL is anything but one of the allowed addresses.</summary>
    public static bool TryGetRegion(string? baseUrl, out string region)
    {
        region = string.Empty;
        var trimmed = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (string.Equals(trimmed, DemoBaseUrl, StringComparison.OrdinalIgnoreCase))
        {
            region = DemoRegion;
            return true;
        }

        foreach (var r in Regions)
        {
            if (string.Equals(trimmed, BaseUrlFor(r), StringComparison.OrdinalIgnoreCase))
            {
                region = r;
                return true;
            }
        }

        return false;
    }

    public static bool IsAllowedBaseUrl(string? baseUrl) => TryGetRegion(baseUrl, out _);

    /// <summary>Same rule as ORBIT's OrbitStore.Details: letters, digits, dot, dash and underscore, 2 to 100 long.</summary>
    public static bool IsValidTenantId(string? tenant)
        => !string.IsNullOrEmpty(tenant)
           && tenant.Length is >= 2 and <= 100
           && tenant.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
}
