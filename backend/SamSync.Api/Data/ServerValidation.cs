using SamSync.Api.Models;

namespace SamSync.Api.Data;

/// <summary>Checks a server sent from the Servers tab before it is saved.</summary>
public static class ServerValidation
{
    public static readonly IReadOnlyList<string> Rags = ["Green", "Amber", "Red"];
    public static readonly IReadOnlyList<string> Owners = ["Softcat Owned", "Customer Owned"];
    public static readonly IReadOnlyList<string> Purposes =
        ["SLM", "Snow Inventory Server", "Snow DB", "Snow Gateway", "SIM", "Snow Extender"];

    private const int MaxNameLength = 200;
    private const int MaxTextLength = 2000;

    /// <summary>Returns an error message, or null when the server is valid.</summary>
    public static string? Validate(MasterServer server, bool isCreate)
    {
        var name = server.ServerName?.Trim() ?? string.Empty;
        if (isCreate && name.Length == 0) return "Server name is required.";
        if (name.Length > MaxNameLength) return $"Server name must be {MaxNameLength} characters or fewer.";
        if (!Rags.Contains(server.HardwareSpecStatus)) return "Spec RAG must be Green, Amber or Red.";
        if (!Rags.Contains(server.ApplicationVersionStatus)) return "Version RAG must be Green, Amber or Red.";
        if (!Owners.Contains(server.Owner)) return "Owner must be Softcat Owned or Customer Owned.";
        if (!Purposes.Contains(server.Purpose)) return $"Purpose must be one of: {string.Join(", ", Purposes)}.";
        if (server.RamGb is < 0 or > 65536) return "RAM must be between 0 and 65536 GB.";

        string?[] texts =
        [
            server.ApplicationVersion, server.OperatingSystem, server.CpuSpec, server.DiskStorageSummary,
            server.BackupMethod, server.BackupFrequency, server.BackupRetentionPeriod,
            server.HardwareSpecComment, server.ApplicationVersionComment
        ];
        if (texts.Any(t => (t?.Length ?? 0) > MaxTextLength)) return $"Text fields must be {MaxTextLength} characters or fewer.";

        return null;
    }

    /// <summary>The overall RAG is the worse of the spec and version RAGs.</summary>
    public static string WorstRag(string spec, string version)
    {
        if (spec == "Red" || version == "Red") return "Red";
        if (spec == "Amber" || version == "Amber") return "Amber";
        return "Green";
    }
}
