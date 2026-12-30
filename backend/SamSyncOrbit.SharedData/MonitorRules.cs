using System.Text.RegularExpressions;

namespace SamSyncOrbit.SharedData;

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record MonitorFolder(string Path, bool IsErrorFolder);

/// <summary>The settings an Admin may push to a monitor. Never a sign-in or a database connection.</summary>
public sealed record MonitorSettings(int IntervalSeconds, string Purpose, IReadOnlyList<string> Services, IReadOnlyList<MonitorFolder> Folders);

/// <summary>Rules for monitor updates and pushed settings (issue #755), shared by Sync and the admin console.</summary>
public static partial class MonitorRules
{
    public const string Testing = "Testing";
    public const string Released = "Released";
    public const int MinIntervalSeconds = 60;
    // A monitor goes Amber after 15 minutes without a check-in (ServerMonitorRules.ApplyStaleness), so stay well under. The agent accepts up to 3600
    public const int MaxIntervalSeconds = 600;
    public const int MaxServices = 50;
    public const int MaxFolders = 20;
    public const int WindowStartHour = 20;
    public const int WindowEndHour = 6;

    public static readonly IReadOnlyList<string> Roles = ["SLM", "Snow Inventory Server", "Snow DB", "Snow Gateway", "SIM", "Snow Extender"];
    public static readonly IReadOnlyList<string> UpdateStates = ["downloading", "installing", "healthy", "rolledBack", "failed"];

    [GeneratedRegex(@"\A[0-9]{1,9}(\.[0-9]{1,9}){1,3}\z")]
    private static partial Regex VersionRegex();

    /// <summary>A version compared by number, with missing parts as 0; null when it isn't one.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (text is null || !VersionRegex().IsMatch(text) || !Version.TryParse(text, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }

    /// <summary>20:00 to 06:00 in London, whatever the clocks are doing.</summary>
    public static bool InInstallWindow(DateTimeOffset now)
    {
        var hour = TimeZoneInfo.ConvertTime(now, LondonClock.Zone).Hour;
        return hour >= WindowStartHour || hour < WindowEndHour;
    }

    /// <summary>Whether this release is offered to a server right now. The one place that decides.</summary>
    public static bool IsOffered(
        string releaseVersion, string releaseState, bool paused, string? installedVersion, bool testGroup,
        bool anyCustomerOff, string? failedVersion, string? installNowVersion, DateTimeOffset now)
    {
        if (!(releaseState == Released || (releaseState == Testing && testGroup)) || paused || anyCustomerOff) return false;
        if (ParseVersion(releaseVersion) is not { } release || ParseVersion(installedVersion) is not { } installed || release <= installed) return false;
        if (failedVersion == releaseVersion) return false;
        return installNowVersion == releaseVersion || InInstallWindow(now);
    }

    [GeneratedRegex(@"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|\z)", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedNameRegex();

    /// <summary>A drive letter path only: no UNC or device paths, no "..". KEEP IN STEP with the agent's PushedSettings.IsLocalFolder.</summary>
    public static bool IsLocalFolderPath(string? path)
    {
        if (path is null || path.Length is < 3 or > 260) return false;
        if (!char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\') return false;
        var rest = path[3..];
        if (rest.Any(c => char.IsControl(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' or '/')) return false;
        return rest.Length == 0 || rest.TrimEnd('\\').Split('\\')
            .All(part => part.Length > 0 && part[^1] is not ('.' or ' ') && !ReservedNameRegex().IsMatch(part));
    }

    // No \ / ; = : a service name never has them, and a connection string can't be written without them
    private static bool IsServiceName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 256 && !name.Any(c => char.IsControl(c) || c is '\\' or '/' or ';' or '=');

    /// <summary>Why these settings can't be pushed, or null. The agent checks them again.</summary>
    public static string? Validate(MonitorSettings s)
    {
        if (s.IntervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds) return $"The check-in interval must be {MinIntervalSeconds} to {MaxIntervalSeconds} seconds.";
        if (!Roles.Contains(s.Purpose)) return $"The role must be one of: {string.Join(", ", Roles)}.";
        if (s.Services is null || s.Services.Count > MaxServices || !s.Services.All(IsServiceName)) return $"Give up to {MaxServices} Windows service names, without \\ / ; or =.";
        if (s.Folders is null || s.Folders.Count > MaxFolders || !s.Folders.All(f => f is not null && IsLocalFolderPath(f.Path)))
            return $"Give up to {MaxFolders} folders, each a full path on a local drive such as C:\\Data, with no \"..\".";
        return null;
    }
}
