using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sync.ServiceMonitor;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "SyncServiceMonitor";
});

builder.Services.Configure<MonitorOptions>(builder.Configuration.GetSection(MonitorOptions.SectionName));
builder.Services.AddSingleton(TimeProvider.System);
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
builder.Services.AddSingleton<IHeartbeatClient, HeartbeatClient>();
builder.Services.AddHostedService<MonitorWorker>();

var host = builder.Build();
await host.RunAsync();
