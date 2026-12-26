using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sync.ServiceMonitor;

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
builder.Services.AddHostedService(sp => new MonitorWorker(
    sp.GetRequiredService<IHostMetricsProbe>(),
    sp.GetRequiredService<IServiceProbe>(),
    sp.GetRequiredService<IFolderProbe>(),
    sp.GetRequiredService<IDatabaseProbe>(),
    sp.GetRequiredService<IMonitorConfigProvider>(),
    sp.GetRequiredService<Func<MonitorOptions, IHeartbeatClient>>(),
    sp.GetRequiredService<ILogger<MonitorWorker>>(),
    sp.GetRequiredService<TimeProvider>()));

var host = builder.Build();
await host.RunAsync();
