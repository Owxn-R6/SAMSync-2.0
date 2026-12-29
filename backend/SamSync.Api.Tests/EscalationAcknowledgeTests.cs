using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #150: Leads acknowledge an escalated case with a note; it is audited and only Leads and Admins may.</summary>
public sealed class EscalationAcknowledgeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task A_Lead_acknowledges_with_a_note_once_and_others_cannot()
    {
        var name = $"esc-{Guid.NewGuid():N}";
        var overdue = Guid.NewGuid();
        var fresh = Guid.NewGuid();
        await using (var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(name).Options))
        {
            var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
            db.Accounts.Add(account);
            db.Cases.AddRange(
                new SharedCase { Id = overdue, AccountId = account.Id, CaseNumber = "CS1", Priority = "1 - Critical", ServicenowCaseId = "sn-1", OpenedAt = DateTimeOffset.UtcNow.AddDays(-30), HumanResponseCheckedAt = DateTimeOffset.UtcNow },
                new SharedCase { Id = fresh, AccountId = account.Id, CaseNumber = "CS2", Priority = "4 - Low", ServicenowCaseId = "sn-2", OpenedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<SamSyncDbContext>>();
            services.RemoveAll<SamSyncDbContext>();
            services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(name));
            services.AddKeyedScoped(DataModes.LiveDbKey, (_, _) => new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(name).Options));
        }));
        HttpClient As(string role)
        {
            var c = app.CreateClient();
            c.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
            c.DefaultRequestHeaders.Add("X-Dev-Role", role);
            return c;
        }
        Task<HttpResponseMessage> Ack(HttpClient c, Guid id, string? note) => c.PostAsJsonAsync($"/api/reports/escalations/{id}/acknowledge", new { note });
        var lead = As("Lead");

        Assert.Equal(HttpStatusCode.Forbidden, (await Ack(As("Support"), overdue, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await As("Support").GetAsync("/api/reports/escalations")).StatusCode);
        // Issue #655: everyone who reads cases gets the SLA watch, ids and hours only
        var watch = (await (await As("Support").GetAsync("/api/reports/sla-watch")).Content.ReadFromJsonAsync<JsonArray>())!.Single()!.AsObject();
        Assert.Equal(overdue, (Guid)watch["id"]!);
        Assert.Equal(["hoursQuiet", "id", "limitHours"], watch.Select(p => p.Key).Order());
        Assert.Equal(HttpStatusCode.BadRequest, (await Ack(lead, overdue, "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Ack(lead, overdue, new string('x', 1001))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Ack(lead, fresh, "Not escalated")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Ack(lead, overdue, "Chasing the engineer")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Ack(As("Admin"), overdue, "Again")).StatusCode);

        var item = (await (await lead.GetAsync("/api/reports/escalations")).Content.ReadFromJsonAsync<JsonObject>())!["items"]!.AsArray().Single()!;
        Assert.Equal(("Acknowledged", "Chasing the engineer", "lead@softcat.com"),
            ((string?)item["state"], (string?)item["acknowledgementNote"], (string?)item["acknowledgedBy"]));
        await using var check = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseInMemoryDatabase(name).Options);
        Assert.Equal(1, await check.AuditLogs.CountAsync(a => a.Action == Escalations.Acknowledged && a.EntityId == overdue));
    }
}
