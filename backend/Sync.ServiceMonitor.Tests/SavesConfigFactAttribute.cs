using Xunit;

namespace Sync.ServiceMonitor.Tests;

/// <summary>
/// Saving the monitor's config locks its folder to SYSTEM and Administrators, so on Windows these tests only work in an
/// administrator's window. CI runs them.
/// </summary>
public sealed class SavesConfigFactAttribute : FactAttribute
{
    public SavesConfigFactAttribute()
    {
        if (OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess)
            Skip = "Run as administrator: saving the config locks its folder to administrators.";
    }
}
