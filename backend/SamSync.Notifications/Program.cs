using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSync.Notifications;
using SamSyncOrbit.SharedData;

var builder = WebApplication.CreateBuilder(args);

var pgConnection = builder.Configuration.GetConnectionString("Default");
var dbConfigured = !string.IsNullOrWhiteSpace(pgConnection);

if (dbConfigured)
{
    builder.Services.AddSharedPostgres(pgConnection!);
    builder.Services.AddHostedService<OutboxNotificationWorker>();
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
        service = "SamSync.Notifications",
        version = "2.0.0",
        dbConfigured,
        dbConnected
    });
});

app.MapGet("/api/notifications", async (IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured) return Results.Ok(Array.Empty<object>());

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    var items = await db.Notifications.AsNoTracking()
        .OrderByDescending(n => n.CreatedAt)
        .Take(50)
        .ToListAsync(ct);
    return Results.Ok(items);
});

app.MapPost("/api/notifications/{id:guid}/read", async (Guid id, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured) return Results.NotFound();

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
    var item = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id, ct);
    if (item is null) return Results.NotFound();

    item.IsRead = true;
    item.ReadAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync(ct);
    return Results.NoContent();
});

app.MapGet("/api/notifications/stream", async (HttpContext ctx, IServiceProvider sp) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";

    while (!ctx.RequestAborted.IsCancellationRequested)
    {
        var unreadCount = 0;
        if (dbConfigured)
        {
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            unreadCount = await db.Notifications.CountAsync(n => !n.IsRead, ctx.RequestAborted);
        }

        var payload = JsonSerializer.Serialize(new { unreadCount, timestamp = DateTimeOffset.UtcNow });
        await ctx.Response.WriteAsync($"event: notification-heartbeat\ndata: {payload}\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

        await Task.Delay(TimeSpan.FromSeconds(15), ctx.RequestAborted);
    }
});

app.Run();
