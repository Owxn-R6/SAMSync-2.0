using SamSyncOrbit.Connectors;

namespace SamSync.FlexeraCases;

/// <summary>
/// The job's settings, from environment variables; the sign-in from the Admin console's connection (AdminSignIn.cs).
/// The sign-in is never logged, never sent anywhere but the Flexera sign-in page, and never typed into any other host.
/// </summary>
public sealed record JobSettings(
    string Username,
    string Password,
    Uri CasesUrl,
    IReadOnlySet<string> SignInHosts,
    Uri EngineUrl,
    string? InternalKey,
    Guid? ConnectionId,
    string? DebugDir,
    TimeSpan Timeout,
    int MaxScrolls,
    string? CaseTab = JobSettings.DefaultCaseTab,
    bool AllCompanyCases = true,
    string? JobKey = null)
{
    /// <summary>The case list's tab that holds every case, open and closed ("Open Cases" is the site's default).</summary>
    public const string DefaultCaseTab = "All Cases";

    public const string DefaultCasesUrl = "https://community.flexera.com/s/case/Case/Default";
    public const string DefaultSignInHosts = "community.flexera.com,flexerasoftware.my.site.com";

    public static (JobSettings? Settings, string? Error) FromEnvironment(
        Func<string, string?> env, FlexeraCommunitySignIn? admin = null)
    {
        // The Admin console connection's sign-in; the variables only while it has none (deprecated)
        var username = admin?.Username ?? env("FLEXERA_COMMUNITY_USERNAME")?.Trim();
        var password = admin?.Password ?? env("FLEXERA_COMMUNITY_PASSWORD");
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            return (null, "No Flexera Community sign-in: add it to the Support cases connection in the Admin console.");
        }

        var engine = env("AUTO_ENGINE_URL")?.Trim();
        if (!Uri.TryCreate(engine, UriKind.Absolute, out var engineUrl) ||
            (engineUrl.Scheme != Uri.UriSchemeHttps && engineUrl.Scheme != Uri.UriSchemeHttp))
        {
            return (null, "AUTO_ENGINE_URL must be the automation engine's address.");
        }

        var hosts = (env("FLEXERA_SIGN_IN_HOSTS") ?? DefaultSignInHosts)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(h => h.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var casesRaw = env("FLEXERA_CASES_URL")?.Trim();
        if (string.IsNullOrEmpty(casesRaw)) casesRaw = DefaultCasesUrl;
        if (!Uri.TryCreate(casesRaw, UriKind.Absolute, out var casesUrl) || casesUrl.Scheme != Uri.UriSchemeHttps ||
            !hosts.Contains(casesUrl.Host))
        {
            return (null, "FLEXERA_CASES_URL must be an https address on one of the sign-in hosts.");
        }

        Guid? connectionId = Guid.TryParse(env("FLEXERA_CONNECTION_ID"), out var id) ? id : admin?.ConnectionId;
        var timeoutMinutes = int.TryParse(env("FLEXERA_TIMEOUT_MINUTES"), out var t) ? Math.Clamp(t, 2, 25) : 10;
        var maxScrolls = int.TryParse(env("FLEXERA_MAX_SCROLLS"), out var m) ? Math.Clamp(m, 0, 100) : 20;
        var debugDir = env("FLEXERA_DEBUG_DIR")?.Trim();
        // FLEXERA_CASE_TAB: the tab to read ("none" keeps the site's default). FLEXERA_ALL_COMPANY_CASES=false reads only the account's own cases.
        var tabRaw = env("FLEXERA_CASE_TAB")?.Trim();
        var caseTab = string.IsNullOrEmpty(tabRaw) ? DefaultCaseTab
            : string.Equals(tabRaw, "none", StringComparison.OrdinalIgnoreCase) ? null
            : tabRaw.Length > 64 ? DefaultCaseTab : tabRaw;
        var allCompany = !string.Equals(env("FLEXERA_ALL_COMPANY_CASES")?.Trim(), "false", StringComparison.OrdinalIgnoreCase);

        return (new JobSettings(
            username, password!, casesUrl, hosts, engineUrl,
            string.IsNullOrWhiteSpace(env("INTERNAL_SERVICE_KEY")) ? null : env("INTERNAL_SERVICE_KEY")!.Trim(),
            connectionId,
            string.IsNullOrEmpty(debugDir) ? null : debugDir,
            TimeSpan.FromMinutes(timeoutMinutes),
            maxScrolls,
            caseTab,
            allCompany,
            string.IsNullOrWhiteSpace(env("FLEXERA_JOB_KEY")) ? null : env("FLEXERA_JOB_KEY")!.Trim()), null);
    }

    /// <summary>True only for an https page on one of the Flexera sign-in hosts: the only place the password may be typed.</summary>
    public bool IsSignInHost(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && SignInHosts.Contains(u.Host);

    /// <summary>Removes the username and password from any text that leaves the job (messages, logs).</summary>
    public string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = text.Replace(Password, "***", StringComparison.Ordinal);
        return s.Replace(Username, "<username>", StringComparison.OrdinalIgnoreCase);
    }

    public override string ToString() => $"JobSettings {{ CasesUrl = {CasesUrl}, EngineUrl = {EngineUrl} }}";
}
