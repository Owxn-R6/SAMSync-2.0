using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSync.Api.Auth;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #595: Sync reads active shared email templates for local drafting and never sends email.</summary>
public sealed class EmailTemplatesTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task In_memory_mode_returns_the_four_seeded_active_templates_to_any_signed_in_role()
    {
        var client = factory.CreateClient();
        foreach (var role in Roles.All)
        {
            client.DefaultRequestHeaders.Remove("X-Dev-Role");
            client.DefaultRequestHeaders.Add("X-Dev-Role", role);
            var res = await client.GetAsync("/api/email-templates");
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var items = (await res.Content.ReadFromJsonAsync<JsonArray>())!;
            Assert.Equal(4, items.Count);
            Assert.Equal(
                ["Incident", "Maintenance", "ServiceUpdate", "Vulnerability"],
                items.Select(i => (string)i!["category"]!).Order().ToArray());
        }
    }

    [Fact]
    public async Task Database_mode_returns_only_active_templates_and_demo_mode_reads_from_live()
    {
        var liveName = $"et-live-{Guid.NewGuid():N}";
        var demoName = $"et-demo-{Guid.NewGuid():N}";
        await using (var live = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(liveName).Options))
        await using (var demo = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(demoName).Options))
        {
            live.EmailTemplates.AddRange(
                new SamEmailTemplate { Id = Guid.NewGuid(), Name = "Active live", Category = "Incident", Subject = "S1", Body = "B1", IsActive = true },
                new SamEmailTemplate { Id = Guid.NewGuid(), Name = "Inactive live", Category = "Maintenance", Subject = "S2", Body = "B2", IsActive = false });
            demo.EmailTemplates.Add(
                new SamEmailTemplate { Id = Guid.NewGuid(), Name = "Demo only", Category = "ServiceUpdate", Subject = "S3", Body = "B3", IsActive = true });
            await live.SaveChangesAsync();
            await demo.SaveChangesAsync();
        }

        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<PlatformDbContext>>();
            services.RemoveAll<PlatformDbContext>();
            services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(demoName));
            services.AddKeyedScoped(DataModes.LiveDbKey, (_, _) =>
                new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(liveName).Options));
            services.AddScoped(_ =>
            {
                var mode = new ActiveDataMode();
                mode.Set(DataModes.Demo);
                return mode;
            });
        }));

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", Roles.ReadOnly);
        var items = (await client.GetFromJsonAsync<JsonArray>("/api/email-templates"))!;
        Assert.Single(items);
        Assert.Equal("Active live", (string?)items[0]!["name"]);
    }

    [Fact]
    public void Sync_email_templates_controller_is_read_only_and_never_sends_email()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        var source = File.ReadAllText(Path.Combine(dir!.FullName, "backend", "SamSync.Api", "Controllers", "EmailTemplatesController.cs"));
        foreach (var forbidden in new[] { "HttpPost", "HttpPut", "HttpDelete", "SendEmailAsync", "SmtpClient", "NotifyEngineClient", "Outbox", "HttpClient" })
            Assert.DoesNotContain(forbidden, source);
    }
}
