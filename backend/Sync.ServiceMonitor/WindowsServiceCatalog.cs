using System.ComponentModel;
using System.Runtime.Versioning;
using System.ServiceProcess;

namespace Sync.ServiceMonitor;

public static class WindowsServiceCatalog
{
    public const string MonitorServiceName = "SyncServiceMonitor";

    public static IReadOnlyList<DiscoveredService> ListInstalledServices()
    {
        if (!OperatingSystem.IsWindows()) return [];
        return ListInstalledServicesWindows();
    }

    public static string GetServiceStatus(string serviceName = MonitorServiceName)
    {
        if (!OperatingSystem.IsWindows()) return "Unavailable";
        return GetServiceStatusWindows(serviceName);
    }

    public static void StartService(string serviceName = MonitorServiceName, int timeoutSeconds = 20)
    {
        if (!OperatingSystem.IsWindows()) return;
        StartServiceWindows(serviceName, timeoutSeconds);
    }

    public static void StopService(string serviceName = MonitorServiceName, int timeoutSeconds = 20)
    {
        if (!OperatingSystem.IsWindows()) return;
        StopServiceWindows(serviceName, timeoutSeconds);
    }

    public static void RestartService(string serviceName = MonitorServiceName, int timeoutSeconds = 20)
    {
        if (!OperatingSystem.IsWindows()) return;
        RestartServiceWindows(serviceName, timeoutSeconds);
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<DiscoveredService> ListInstalledServicesWindows()
    {
        var results = new List<DiscoveredService>();
        foreach (var sc in ServiceController.GetServices())
        {
            using (sc)
            {
                string status;
                try
                {
                    status = sc.Status.ToString();
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    status = "Unknown";
                }

                results.Add(new DiscoveredService(
                    sc.ServiceName,
                    sc.DisplayName,
                    status,
                    ServerRolePresets.IsSnowOrSqlService(sc.ServiceName, sc.DisplayName)));
            }
        }

        return results
            .OrderByDescending(s => s.IsSnowOrSqlRelated)
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [SupportedOSPlatform("windows")]
    private static string GetServiceStatusWindows(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.Status.ToString();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return "NotInstalled";
        }
    }

    [SupportedOSPlatform("windows")]
    private static void StartServiceWindows(string serviceName, int timeoutSeconds)
    {
        using var sc = new ServiceController(serviceName);
        if (sc.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
        {
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(timeoutSeconds));
            return;
        }
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(timeoutSeconds));
    }

    [SupportedOSPlatform("windows")]
    private static void StopServiceWindows(string serviceName, int timeoutSeconds)
    {
        using var sc = new ServiceController(serviceName);
        if (sc.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
        {
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(timeoutSeconds));
            return;
        }
        sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(timeoutSeconds));
    }

    [SupportedOSPlatform("windows")]
    private static void RestartServiceWindows(string serviceName, int timeoutSeconds)
    {
        using var sc = new ServiceController(serviceName);
        if (sc.Status != ServiceControllerStatus.Stopped)
        {
            if (sc.Status != ServiceControllerStatus.StopPending) sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(timeoutSeconds));
        }
        sc.Start();
        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(timeoutSeconds));
    }
}
