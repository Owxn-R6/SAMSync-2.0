using System.Runtime.InteropServices;

namespace Sync.ServiceMonitor;

public interface IHostMetricsProbe
{
    Task<HostMetrics> ProbeAsync(CancellationToken ct);
}

public sealed class HostMetricsProbe : IHostMetricsProbe
{
    public async Task<HostMetrics> ProbeAsync(CancellationToken ct)
    {
        var cpuPct = await MeasureCpuPercentAsync(ct);
        var (ramUsedGb, ramTotalGb) = MeasureMemoryGb();
        var drives = MeasureFixedDrives();
        return new HostMetrics(cpuPct, ramUsedGb, ramTotalGb, drives, RuntimeInformation.OSDescription.Trim());
    }

    private static async Task<int> MeasureCpuPercentAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!TryGetWindowsCpuTimes(out var idle1, out var kernel1, out var user1)) return 0;
            await Task.Delay(250, ct);
            if (!TryGetWindowsCpuTimes(out var idle2, out var kernel2, out var user2)) return 0;

            var idle = idle2 - idle1;
            var total = (kernel2 - kernel1) + (user2 - user1);
            if (total == 0) return 0;
            var busy = total > idle ? total - idle : 0;
            return Math.Clamp((int)Math.Round((busy * 100.0) / total), 0, 100);
        }

        if (OperatingSystem.IsLinux() && TryReadLinuxCpu(out var total1, out var idleL1))
        {
            await Task.Delay(250, ct);
            if (TryReadLinuxCpu(out var total2, out var idleL2))
            {
                var totalDiff = total2 - total1;
                var idleDiff = idleL2 - idleL1;
                if (totalDiff > 0)
                {
                    return Math.Clamp((int)Math.Round(((totalDiff - idleDiff) * 100.0) / totalDiff), 0, 100);
                }
            }
        }

        return 0;
    }

    private static (double UsedGb, int TotalGb) MeasureMemoryGb()
    {
        const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;

        if (OperatingSystem.IsWindows())
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref status) && status.ullTotalPhys > 0)
            {
                var used = (status.ullTotalPhys - status.ullAvailPhys) / bytesPerGb;
                var total = (int)Math.Round(status.ullTotalPhys / bytesPerGb);
                return (Math.Round(used, 2), total);
            }
        }
        else if (OperatingSystem.IsLinux() && File.Exists("/proc/meminfo"))
        {
            ulong totalKb = 0, availKb = 0;
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) totalKb = ParseMemInfoKb(line);
                else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) availKb = ParseMemInfoKb(line);
            }
            if (totalKb > 0)
            {
                var usedGb = ((totalKb > availKb ? totalKb - availKb : 0) * 1024.0) / bytesPerGb;
                var totalGb = (int)Math.Round((totalKb * 1024.0) / bytesPerGb);
                return (Math.Round(usedGb, 2), totalGb);
            }
        }

        var memInfo = GC.GetGCMemoryInfo();
        var fallbackTotal = (int)Math.Round(memInfo.TotalAvailableMemoryBytes / bytesPerGb);
        return (0, fallbackTotal);
    }

    private static IReadOnlyList<DrivePayload> MeasureFixedDrives()
    {
        const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
        var list = new List<DrivePayload>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed) continue;
            try
            {
                if (!drive.IsReady) continue;
                var totalGb = (int)Math.Round(drive.TotalSize / bytesPerGb);
                var freeGb = (int)Math.Round(drive.AvailableFreeSpace / bytesPerGb);
                list.Add(new DrivePayload(drive.Name, totalGb, freeGb));
            }
            catch (IOException)
            {
                // Skip transiently unavailable volumes.
            }
            catch (UnauthorizedAccessException)
            {
                // Skip inaccessible volumes.
            }
        }
        return list.Take(20).ToList();
    }

    private static ulong ParseMemInfoKb(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && ulong.TryParse(parts[1], out var val) ? val : 0;
    }

    private static bool TryReadLinuxCpu(out ulong total, out ulong idle)
    {
        total = 0;
        idle = 0;
        if (!File.Exists("/proc/stat")) return false;
        var first = File.ReadLines("/proc/stat").FirstOrDefault();
        if (first is null || !first.StartsWith("cpu ", StringComparison.Ordinal)) return false;
        var parts = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5) return false;
        for (var i = 1; i < parts.Length; i++)
        {
            if (!ulong.TryParse(parts[i], out var v)) continue;
            total += v;
            if (i == 4 || i == 5) idle += v; // idle + iowait
        }
        return total > 0;
    }

    private static bool TryGetWindowsCpuTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        idle = kernel = user = 0;
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt)) return false;
        idle = ToUInt64(idleFt);
        kernel = ToUInt64(kernelFt);
        user = ToUInt64(userFt);
        return true;
    }

    private static ulong ToUInt64(FILETIME ft) => ((ulong)(uint)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public int dwLowDateTime;
        public int dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
