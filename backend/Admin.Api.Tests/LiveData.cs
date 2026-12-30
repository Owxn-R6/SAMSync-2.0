using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Tests;

/// <summary>Issue #784: live data is locked unless the switch says live, so tests of those areas unlock it first.</summary>
internal static class LiveData
{
    public static WebApplicationFactory<Program> Unlocked(this WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        Switch(scope.ServiceProvider.GetRequiredService<SamSyncDbContext>(), DataModes.Live);
        return app;
    }

    public static void Switch(SamSyncDbContext db, string mode)
    {
        var row = db.AppSettings.FirstOrDefault(s => s.Key == DataModes.SettingKey);
        if (row is null) db.AppSettings.Add(row = new SharedAppSetting { Key = DataModes.SettingKey });
        row.Value = mode;
        db.SaveChanges();
    }

    /// <summary>For a host pointed at a Postgres that isn't there: an unreadable switch is locked, so give it one that reads live.</summary>
    public static void ReadsLive(this IServiceCollection services)
    {
        foreach (var d in services.Where(d => d.ServiceType == typeof(SamSyncDbContext)
                     || (d.ServiceType.IsGenericType && d.ServiceType.GenericTypeArguments.Contains(typeof(SamSyncDbContext)))).ToList())
            services.Remove(d);
        var name = $"live-{Guid.NewGuid():N}";
        services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(name));
        using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(name).Options);
        Switch(db, DataModes.Live);
    }
}
