using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sync.ServiceMonitor;

// The one-time SYSTEM task starts a copy of this program with --apply-update
if (args.Contains("--apply-update"))
{
    var files = new UpdateFiles(UpdateFiles.DefaultDirectory);
    if (!files.Runner.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) return 1;
    await new Updater(files, new WindowsUpdateSystem(files), UpdateKeys.Load(), MonitorConfigStore.ResolveConfigPath(args)).RunAsync();
    return 0;
}

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = WindowsServiceCatalog.MonitorServiceName;
});

var fallbackOptions = new MonitorOptions();
builder.Configuration.GetSection(MonitorOptions.SectionName).Bind(fallbackOptions);
var configPath = MonitorConfigStore.ResolveConfigPath(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISecretProtector, WindowsDpapiSecretProtector>();
builder.Services.AddSingleton<IMonitorConfigProvider>(sp =>
    new MonitorConfigFileProvider(configPath, sp.GetRequiredService<ISecretProtector>(), fallbackOptions));
builder.Services.AddSingleton<IHostMetricsProbe, HostMetricsProbe>();
builder.Services.AddSingleton<IServiceProbe, WindowsServiceProbe>();
builder.Services.AddSingleton<IFolderProbe, FolderQueueProbe>();
builder.Services.AddSingleton<IDatabaseProbe, SqlDatabaseProbe>();
builder.Services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
{
    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
})
{
    Timeout = TimeSpan.FromSeconds(30)
});
builder.Services.AddSingleton<Func<MonitorOptions, IHeartbeatClient>>(sp =>
    opts => new HeartbeatClient(
        sp.GetRequiredService<HttpClient>(),
        Options.Create(opts),
        sp.GetRequiredService<TimeProvider>()));
// Only the installed Windows service updates itself, never a console or development run
builder.Services.AddSingleton(sp =>
{
    var files = new UpdateFiles(UpdateFiles.DefaultDirectory);
    return new UpdateAgent(
        files,
        new WindowsUpdateSystem(files),
        UpdateKeys.Load(),
        typeof(UpdateAgent).Assembly.GetName().Version!.ToString(3),
        sp.GetRequiredService<ILogger<UpdateAgent>>(),
        sp.GetRequiredService<TimeProvider>());
});
builder.Services.AddHostedService(sp => new MonitorWorker(
    sp.GetRequiredService<IHostMetricsProbe>(),
    sp.GetRequiredService<IServiceProbe>(),
    sp.GetRequiredService<IFolderProbe>(),
    sp.GetRequiredService<IDatabaseProbe>(),
    sp.GetRequiredService<IMonitorConfigProvider>(),
    sp.GetRequiredService<Func<MonitorOptions, IHeartbeatClient>>(),
    sp.GetRequiredService<ILogger<MonitorWorker>>(),
    sp.GetRequiredService<TimeProvider>(),
    WindowsServiceHelpers.IsWindowsService() ? sp.GetRequiredService<UpdateAgent>() : null,
    sp.GetRequiredService<ISecretProtector>()));

var host = builder.Build();
await host.RunAsync();
return 0;
