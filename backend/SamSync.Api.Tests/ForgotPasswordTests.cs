using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>"Forgot password" needs no sign-in, so it alerts the Admins at most once per person per 15 minutes.</summary>
public sealed class ForgotPasswordTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Repeated_requests_alert_the_Admins_only_once()
    {
        var dbName = $"forgot-{Guid.NewGuid():N}";
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.RemoveAll<PlatformDbContext>();
            services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        }));

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            db.Users.AddRange(
                new SharedUser { Id = Guid.NewGuid(), FullName = "Admin One", Email = "admin1@example.test", AppRole = Roles.Admin },
                new SharedUser { Id = Guid.NewGuid(), FullName = "Admin Two", Email = "admin2@example.test", AppRole = Roles.Admin },
                new SharedUser { Id = Guid.NewGuid(), FullName = "Consultant", Email = "consultant@example.test", AppRole = Roles.Consultant });
            await db.SaveChangesAsync();
        }

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        for (var i = 0; i < 5; i++)
        {
            var res = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "consultant@example.test" });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        }

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            Assert.Equal(2, await db.Notifications.CountAsync(n => n.EventType == "PasswordResetRequested"));
            Assert.Equal(1, await db.AuditLogs.CountAsync(l => l.Action == "PasswordResetRequested"));
        }
    }
}
