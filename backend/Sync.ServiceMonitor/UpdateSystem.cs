using System.Diagnostics;
using System.Security;
using System.ServiceProcess;
using System.Text;

namespace Sync.ServiceMonitor;

/// <summary>The parts of an update that touch Windows.</summary>
public interface IUpdateSystem
{
    /// <summary>Copies the agent aside and starts it as a SYSTEM scheduled task.</summary>
    void StartUpdater();
    void RunUpdaterTask();
    void DeleteUpdaterTask();
    int Msiexec(IReadOnlyList<string> arguments);
    void StartService();
    Task DelayAsync(TimeSpan delay);
}

public sealed class WindowsUpdateSystem(UpdateFiles files) : IUpdateSystem
{
    private const string TaskName = "SyncServiceMonitorUpdate";

    public void StartUpdater()
    {
        // The MSI replaces the install folder, so the updater runs from a full copy of it
        if (Directory.Exists(files.Runner)) Directory.Delete(files.Runner, recursive: true);
        var source = AppContext.BaseDirectory;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(files.Runner, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        var exe = Path.Combine(files.Runner, "Sync.ServiceMonitor.exe");
        // Runs when asked, and again at boot until the updater deletes the task: that is what survives a reboot
        File.WriteAllText(files.TaskXml, $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><BootTrigger><Enabled>true</Enabled><Delay>PT1M</Delay></BootTrigger></Triggers>
              <Principals><Principal id="system"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
              </Settings>
              <Actions Context="system"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>--apply-update</Arguments></Exec></Actions>
            </Task>
            """, Encoding.Unicode);
        Run("schtasks.exe", ["/Create", "/TN", TaskName, "/XML", files.TaskXml, "/F"], mustSucceed: true);
        RunUpdaterTask();
    }

    public void RunUpdaterTask() => Run("schtasks.exe", ["/Run", "/TN", TaskName], mustSucceed: true);

    public void DeleteUpdaterTask() => Run("schtasks.exe", ["/Delete", "/TN", TaskName, "/F"]);

    public int Msiexec(IReadOnlyList<string> arguments) => Run("msiexec.exe", arguments);

    public void StartService()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var service = new ServiceController(WindowsServiceCatalog.MonitorServiceName);
            if (service.Status == ServiceControllerStatus.Stopped) service.Start();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Not installed or already starting: the health wait is what decides
        }
    }

    public Task DelayAsync(TimeSpan delay) => Task.Delay(delay);

    private static int Run(string tool, IReadOnlyList<string> arguments, bool mustSucceed = false)
    {
        // Full path: never whatever "msiexec" the search path finds first
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool)) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {tool}.");
        process.WaitForExit();
        if (mustSucceed && process.ExitCode != 0) throw new InvalidOperationException($"{tool} ended with code {process.ExitCode}.");
        return process.ExitCode;
    }
}
