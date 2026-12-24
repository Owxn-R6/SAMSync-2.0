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

/// <summary>
/// Issue #148: "forgot password" needs no sign-in, so it answers the same whether or not the email has an account, and does the
/// work afterwards. With no email set up (no notification engine here), the Admins are told, without the link.
/// </summary>
public sealed class ForgotPasswordTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task The_answer_gives_nothing_away_and_the_Admins_hear_when_no_email_can_go()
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
        async Task<string> Ask(string email)
        {
            var res = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email });
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            return await res.Content.ReadAsStringAsync();
        }

        Assert.Equal(await Ask("nobody@example.test"), await Ask("consultant@example.test"));

        // The work happens after the answer, so wait for it
        using var scopeAfter = app.Services.CreateScope();
        var after = scopeAfter.ServiceProvider.GetRequiredService<PlatformDbContext>();
        for (var i = 0; i < 50 && await after.Notifications.CountAsync() < 2; i++) await Task.Delay(100);
        var notes = await after.Notifications.Where(n => n.EventType == "PasswordResetRequested").ToListAsync();
        Assert.Equal(2, notes.Count);
        Assert.All(notes, n => Assert.DoesNotContain("set-password", n.Message));
        Assert.Equal(1, await after.AuditLogs.CountAsync(l => l.Action == "PasswordResetRequested"));
    }
}
