using System.Text.RegularExpressions;

namespace Sync.ServiceMonitor;

public sealed record PushedFolder(string? Path, bool? IsErrorFolder);

/// <summary>Settings sent by Sync. They never carry a sign-in or a connection string.</summary>
public sealed record PushedSettings(int? Revision, int? IntervalSeconds, string? Purpose, string?[]? Services, PushedFolder?[]? Folders)
{
    public const int MaxServices = 50, MaxFolders = 20;

    /// <summary>Null when every value is acceptable, otherwise why not. Nothing from the request is echoed back.</summary>
    public string? Validate()
    {
        if (Revision is null or <= 0) return "The settings revision is not valid.";
        if (IntervalSeconds is null or < 60 or > 3600) return "The check-in interval must be 60 to 3600 seconds.";
        if (Purpose is null || !ServerRolePresets.AllPurposes.Contains(Purpose)) return "The server role is not known.";
        if (Services is null || Services.Length > MaxServices) return $"Send at most {MaxServices} services.";
        if (!Services.All(IsServiceName)) return "A service name is not valid.";
        if (Folders is null || Folders.Length > MaxFolders) return $"Send at most {MaxFolders} folders.";
        if (!Folders.All(f => f is { IsErrorFolder: not null } && IsLocalFolder(f.Path)))
            return "Folders must be full paths on a local drive.";
        return null;
    }

    private static bool IsServiceName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 256 && !name.Any(c => char.IsControl(c) || c is '/' or '\\');

    /// <summary>A drive letter path only: no UNC or device paths, no "..", nothing Windows would read as something else.</summary>
    public static bool IsLocalFolder(string? path)
    {
        if (path is null || path.Length > 260 || !Regex.IsMatch(path, @"\A[A-Za-z]:\\")) return false;
        var rest = path[3..];
        if (rest.Any(c => char.IsControl(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' or '/')) return false;
        if (rest.Length == 0) return true;
        return rest.TrimEnd('\\').Split('\\').All(part =>
            part.Length > 0
            && part[^1] is not ('.' or ' ') // also rules out "." and ".."
            && !Regex.IsMatch(part, @"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|\z)", RegexOptions.IgnoreCase));
    }

    /// <summary>Saves a newer revision, leaving the sign-in and database as they are. Returns why it was refused, or null.</summary>
    public string? Apply(string configPath, ISecretProtector protector)
    {
        if (Validate() is { } problem) return problem;
        if (!File.Exists(configPath)) return "This server has no saved configuration to change.";
        try
        {
            var options = MonitorConfigStore.Load(configPath, protector);
            if (Revision <= options.SettingsRevision) return null;

            options.SettingsRevision = Revision!.Value;
            options.IntervalSeconds = IntervalSeconds!.Value;
            options.Purpose = Purpose!;
            options.Services = [.. Services!.Select(s => s!)];
            options.Folders = [.. Folders!.Select(f => new FolderWatchOptions { Path = f!.Path!, IsErrorFolder = f.IsErrorFolder!.Value })];
            MonitorConfigStore.Save(configPath, options, protector);
            return null;
        }
        catch (Exception)
        {
            return "The settings could not be saved on the server.";
        }
    }
}
