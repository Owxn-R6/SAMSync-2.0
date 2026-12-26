using Sync.ServiceMonitor;

namespace Sync.ServiceMonitor.Configurator;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--apply-install", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                return InstallCliRunner.Run(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to apply Sync Service Monitor configuration: {ex.Message}");
                return 1;
            }
        }

        var configPath = MonitorConfigStore.ResolveConfigPath(args);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ConfiguratorForm(configPath));
        return 0;
    }
}
