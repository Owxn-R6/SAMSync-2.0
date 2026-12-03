using Microsoft.EntityFrameworkCore;
using SamSync.Automation;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Messaging;

var builder = WebApplication.CreateBuilder(args);

var pgConnection = builder.Configuration.GetConnectionString("Default");
var dbConfigured = !string.IsNullOrWhiteSpace(pgConnection);

if (dbConfigured)
{
    builder.Services.AddSharedPostgres(pgConnection!);
    builder.Services.AddScoped<IMessageBus, PostgresOutboxMessageBus>();
    builder.Services.AddSingleton<ScheduledAutomationWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ScheduledAutomationWorker>());
}

var app = builder.Build();

app.MapGet("/health", async (IServiceProvider sp, CancellationToken ct) =>
{
    var dbConnected = false;
    if (dbConfigured)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        dbConnected = await db.Database.CanConnectAsync(ct);
    }

    return Results.Ok(new
    {
        status = "healthy",
        service = "SamSync.Automation",
        version = "2.0.0",
        dbConfigured,
        dbConnected
    });
});

app.MapGet("/api/jobs/runs", async (IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.Ok(new { runs = Array.Empty<object>(), watermarks = Array.Empty<object>() });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    var runs = await db.AutomationJobRuns.AsNoTracking()
        .OrderByDescending(r => r.StartedAt)
        .Take(30)
        .ToListAsync(ct);
    var watermarks = await db.SyncWatermarks.AsNoTracking()
        .OrderBy(w => w.IntegrationName)
        .ToListAsync(ct);
    return Results.Ok(new { runs, watermarks });
});

app.MapPost("/api/jobs/trigger/{jobName}", async (string jobName, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    var run = await worker.RunJobAsync(jobName, "Manual", ct);
    return Results.Ok(run);
});

app.Run();
