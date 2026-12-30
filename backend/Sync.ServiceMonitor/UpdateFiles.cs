using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace Sync.ServiceMonitor;

/// <summary>A release as Sync offers it. Also kept on disk so it can be verified again before every install.</summary>
public sealed record UpdateOffer(string Version, byte[] Manifest, string KeyId, byte[] Signature);

/// <summary>Where the current update has got to. State is what Sync is told; Phase is where the updater resumes after a reboot.</summary>
public sealed record UpdateState(
    string Version, string State, string? Error, DateTimeOffset StartedAt,
    string? Phase = null, string? PreviousVersion = null, bool Reported = false);

public sealed record HealthMark(string Version, DateTimeOffset At);

public static class UpdateStates
{
    public const string Downloading = "downloading", Installing = "installing", Healthy = "healthy", RolledBack = "rolledBack", Failed = "failed";
}

public static class UpdatePhases
{
    public const string Staged = "staged", Installing = "installing", Waiting = "waiting", RollingBack = "rollingBack";
}

/// <summary>The updates folder. Everything in it can end up running as SYSTEM, so only SYSTEM and Administrators may touch it.</summary>
public sealed class UpdateFiles(string directory, bool protect = true)
{
    public const string DefaultDirectory = @"C:\ProgramData\Sync\ServiceMonitor\updates";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Root { get; } = Path.GetFullPath(directory);
    public string Msi => Path.Combine(Root, "update.msi");
    public string PartialMsi => Path.Combine(Root, "update.msi.part");
    public string Offer => Path.Combine(Root, "offer.json");
    public string State => Path.Combine(Root, "state.json");
    public string Healthy => Path.Combine(Root, "healthy.json");
    public string LastGoodMsi => Path.Combine(Root, "lastgood.msi");
    public string LastGoodOffer => Path.Combine(Root, "lastgood.json");
    public string ConfigBackup => Path.Combine(Root, "config.backup.json");
    public string Lock => Path.Combine(Root, "update.lock");
    public string Runner => Path.Combine(Root, "runner");
    public string TaskXml => Path.Combine(Root, "task.xml");
    public string Log => Path.Combine(Root, "updater.log");
    public string MsiLog => Path.Combine(Root, "msiexec.log");

    /// <summary>Creates the folder, or takes it back. Call before trusting anything in it.</summary>
    public void Ensure()
    {
        if (!protect || !OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Root);
            return;
        }

        // Ordinary users can create folders under ProgramData, so own the whole chain: ...\Sync, ...\ServiceMonitor, ...\updates
        var monitor = Path.GetDirectoryName(Root)!;
        foreach (var path in new[] { Path.GetDirectoryName(monitor)!, monitor, Root })
        {
            var info = new DirectoryInfo(path);
            if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidOperationException("The update folder has been redirected.");
            }

            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            // Somebody else's updates folder: nothing inside it can be trusted
            if (path == Root && info.Exists)
            {
                var owner = info.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                if (!system.Equals(owner) && !admins.Equals(owner))
                {
                    info.Delete(recursive: true);
                    info.Refresh();
                }
            }

            var security = new DirectorySecurity();
            security.SetOwner(admins);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            if (info.Exists) info.SetAccessControl(security);
            else info.Create(security);
        }
    }

    /// <summary>The lock that keeps it to one update at a time, or null when someone else holds it.</summary>
    public FileStream? TryLock()
    {
        try
        {
            return new FileStream(Lock, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public T? Read<T>(string path) where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json) : null;
            }
            catch (JsonException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(100); // being replaced by the other process
            }
        }
    }

    public void Write<T>(string path, T value)
    {
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Json);
            stream.Flush(flushToDisk: true);
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>
    /// Verifies the signed manifest, then the file against it. The returned stream denies writing and deleting,
    /// so the file that was checked is the file that gets installed for as long as it is held open.
    /// </summary>
    public static FileStream OpenVerified(
        string msiPath, UpdateOffer offer, IReadOnlyDictionary<string, string> keys, out UpdateManifest manifest)
    {
        manifest = VerifyOffer(offer, keys);
        var stream = new FileStream(msiPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length != manifest.MsiSize) throw new InvalidDataException("The installer is not the size in the signed release.");
            if (Convert.ToHexStringLower(SHA256.HashData(stream)) != manifest.MsiSha256)
                throw new InvalidDataException("The installer does not match the signed hash.");
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static UpdateManifest VerifyOffer(UpdateOffer offer, IReadOnlyDictionary<string, string> keys)
    {
        var manifest = UpdateManifest.Verify(offer.Manifest, offer.KeyId, offer.Signature, keys);
        if (manifest.Version != offer.Version) throw new InvalidDataException("The offered version does not match the signed release.");
        return manifest;
    }

    public static bool IsHigher(string version, string installed) => System.Version.Parse(version) > System.Version.Parse(installed);
}
