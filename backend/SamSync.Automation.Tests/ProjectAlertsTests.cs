using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Issues #781 and #782: the built-in "Project Time and Leaver Alerts" rule.</summary>
public sealed class ProjectAlertsTests
{
    private sealed record Sent(Guid To, string Type, string Title, string Message, string Link);

    [Fact]
    public async Task One_grouped_alert_per_person_and_reason_told_once_and_again_after_it_clears()
    {
        await using var factory = new AutomationTestHostFactory(_ => new HttpResponseMessage());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, NullLogger.Instance, CancellationToken.None);
        Assert.True((await db.AutomationRules.SingleAsync(r => r.JobKey == ProjectAlerts.JobKey)).IsEnabled);
        var worker = ActivatorUtilities.CreateInstance<ScheduledAutomationWorker>(scope.ServiceProvider);

        SharedUser Person(string name, string team, string role = "Consultant", bool active = true)
            => new() { Id = Guid.NewGuid(), FullName = name, Email = $"{name}@example.test", TeamName = team, AppRole = role, IsActive = active };
        var consultant = Person("Carl", "SAM Technical");
        var cjt = Person("Ann", "Customer Journey", "CJT");
        var techLead = Person("Tess", "SAM Technical", "Lead");
        var cjLead = Person("Cleo", "Customer Journey", "Lead");
        var otherLead = Person("Ivan", "SAM Intelligence", "Lead");
        var goneLead = Person("Gina", "SAM Technical", "Lead", active: false);
        var account = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso" };
        SamConsultancyProject Project(string name, decimal hours, string status = "In Progress")
            => new() { Id = Guid.NewGuid(), AccountId = account.Id, ProjectName = name, EstimatedHours = hours, StatusCode = status, ConsultantUserId = consultant.Id, CjtUserId = cjt.Id };
        var risk = Project("Alpha", 10);
        var over = Project("Beta", 2);
        var fine = Project("Gamma", 100);
        var done = Project("Done", 1, "Completed");
        SamConsultancyTask Task(SamConsultancyProject p, decimal planned, decimal? taken, string status = "In Progress")
            => new() { Id = Guid.NewGuid(), ProjectId = p.Id, TaskName = "t", EstimatedHours = planned, ActualHours = taken, StatusCode = status };
        var riskTask = Task(risk, 10, 9);
        var stillToDo = Task(risk, 3, null, "New");   // 9 taken, 1 left on the first, 3 to come: 13 against 10
        db.AddRange(consultant, cjt, techLead, cjLead, otherLead, goneLead, account, risk, over, fine, done,
            riskTask, stillToDo, Task(over, 2, 3), Task(fine, 2, 1), Task(done, 1, 5, "Completed"));
        await db.SaveChangesAsync();

        var seen = 0;
        async Task<List<Sent>> Run()
        {
            await worker.RunJobAsync(ProjectAlerts.JobKey, "Manual", CancellationToken.None);
            var all = await db.OutboxEvents.Where(e => e.EventType.StartsWith("samsync.consultancy.project_")).OrderBy(e => e.CreatedAt).Select(e => new { e.EventType, e.PayloadJson }).ToListAsync();
            var fresh = all.Skip(seen).Select(e =>
            {
                var p = JsonSerializer.Deserialize<JsonElement>(e.PayloadJson);
                string S(string key) => p.GetProperty(key).GetString()!;
                return new Sent(p.GetProperty("recipientUserId").GetGuid(), e.EventType, S("title"), S("message"), S("deepLinkUrl"));
            }).ToList();
            seen = all.Count;
            return fresh;
        }
        Guid[] everyone = [consultant.Id, cjt.Id, techLead.Id, cjLead.Id];

        // One notification each, listing both
        var sent = await Run();
        Assert.Equal(everyone.Order(), sent.Select(s => s.To).Order());
        Assert.All(sent, s => Assert.Equal((ProjectAlerts.TimeEvent, "2 projects may run out of time", "Alpha, Beta.", "/consultancy?flag=time"), (s.Type, s.Title, s.Message, s.Link)));
        Assert.Empty(await Run());

        // AtRisk then Over is told again, with the one project's own link
        riskTask.ActualHours = 11;
        await db.SaveChangesAsync();
        sent = await Run();
        Assert.Equal(4, sent.Count);
        Assert.All(sent, s => Assert.Equal(("1 project may run out of time", "Alpha.", $"/consultancy/{risk.Id}"), (s.Title, s.Message, s.Link)));
        Assert.Empty(await Run());

        // Cleared, then back: told again
        risk.EstimatedHours = 100;
        await db.SaveChangesAsync();
        Assert.Empty(await Run());
        risk.EstimatedHours = 10;
        await db.SaveChangesAsync();
        Assert.Equal(4, (await Run()).Count);

        // The consultant leaves: never told, and everybody else gets one for all their projects
        consultant.IsActive = false;
        await db.SaveChangesAsync();
        sent = await Run();
        Assert.Equal(everyone.Skip(1).Order(), sent.Select(s => s.To).Order());
        Assert.All(sent, s => Assert.Equal((ProjectAlerts.PeopleEvent, "3 projects need a new consultant or CJT", "Alpha, Beta, Gamma."), (s.Type, s.Title, s.Message)));
        Assert.Empty(await Run());

        // Back, then gone again (moved team this time)
        consultant.IsActive = true;
        await db.SaveChangesAsync();
        Assert.Empty(await Run());
        consultant.TeamName = "Delivery";
        await db.SaveChangesAsync();
        Assert.Equal(3, (await Run()).Count);
    }
}
