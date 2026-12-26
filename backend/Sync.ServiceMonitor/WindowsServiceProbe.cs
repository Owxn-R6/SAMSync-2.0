using System.ComponentModel;
using System.ServiceProcess;

namespace Sync.ServiceMonitor;

public interface IServiceProbe
{
    IReadOnlyList<ServiceStatusPayload> Probe(IReadOnlyList<string> serviceNames);
}

public sealed class WindowsServiceProbe : IServiceProbe
{
    public IReadOnlyList<ServiceStatusPayload> Probe(IReadOnlyList<string> serviceNames)
    {
        if (serviceNames.Count == 0) return [];

        var results = new List<ServiceStatusPayload>(serviceNames.Count);
        foreach (var rawName in serviceNames)
        {
            var name = rawName?.Trim();
            if (string.IsNullOrEmpty(name)) continue;

            if (!OperatingSystem.IsWindows())
            {
                results.Add(new ServiceStatusPayload(name, "Stopped"));
                continue;
            }

            try
            {
                using var sc = new ServiceController(name);
                results.Add(new ServiceStatusPayload(name, sc.Status.ToString()));
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                results.Add(new ServiceStatusPayload(name, "NotFound"));
            }
        }

        return results;
    }
}
