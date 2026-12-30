using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #486: people are saved as user ids on a real PostgreSQL, and the names sent back are the users'. Runs where
/// SAMSYNC_TEST_PG names a throwaway server (CI does); without it the test fails and says how to start one.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class PeopleAssignmentPostgresTests
{
    private const string Actor = "lead@example.test";
    private static string Server => TestEnvironment.Postgres;

    [Fact]
    public async Task Projects_tasks_documents_cases_and_follow_ups_save_people_by_user_id()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(connection).Options);
            await db.Database.EnsureCreatedAsync();
            var (lead, ann, bob) = (new SharedUser { Id = Guid.NewGuid(), FullName = "Lee Lead", Email = Actor },
                new SharedUser { Id = Guid.NewGuid(), FullName = "Ann Lee", Email = "ann@example.test" },
                new SharedUser { Id = Guid.NewGuid(), FullName = "Bob Day", Email = "bob@example.test", TeamName = "SAM Technical" });
            var accountId = Guid.NewGuid();
            db.AddRange(lead, ann, bob, new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            // A project starts with whoever made it, unless someone is picked; a changed consultant is saved (it used to be dropped)
            var project = await repo.CreateProjectAsync(new ConsultancyProject { AccountId = accountId.ToString(), ProjectName = "Healthcheck" }, Actor);
            Assert.Equal(("Lee Lead", lead.Id.ToString()), (project.Consultant, project.ConsultantUserId));
            project.ConsultantUserId = ann.Id.ToString();
            project.Consultant = "typed text is ignored";
            (project.CjtUserId, project.EstimatedHours) = (bob.Id.ToString(), 22.5m);
            var changed = (await repo.UpdateProjectAsync(project.Id, project, Actor))!;
            Assert.Equal(("Ann Lee", "Bob Day"), (changed.Consultant, changed.Cjt));
            db.ChangeTracker.Clear();
            var read = (await repo.GetProjectsAsync()).Single();
            Assert.Equal(("Bob Day", bob.Id.ToString(), 22.5m), (read.Cjt, read.CjtUserId, read.EstimatedHours));

            // This is about who is saved: a project from before SOWs drove tasks
            await db.ConsultancyProjects.ExecuteUpdateAsync(s => s.SetProperty(p => p.SowRequired, false));
            db.ChangeTracker.Clear();

            var task = await repo.CreateTaskAsync(new ConsultancyTask { ProjectId = project.Id, TaskName = "Kick-off", AssignedUserId = bob.Id.ToString() }, Actor);
            Assert.Equal("Bob Day", task.AssignedTo);
            task.AssignedUserId = "";
            Assert.Equal("", (await repo.UpdateTaskAsync(task.Id, task, Actor))!.AssignedTo);

            // A booked date can be set and then cleared again
            foreach (var booked in new[] { "2027-01-04", "" })
            {
                task.BookedDate = booked;
                await repo.UpdateTaskAsync(task.Id, task, Actor);
                Assert.Equal(booked, (await repo.GetTasksAsync()).Single(t => t.Id == task.Id).BookedDate);
            }

            var doc = await repo.CreateDocumentAsync(new SamDocument { DocumentName = "Report", AccountId = accountId.ToString(), ConsultantUserId = ann.Id.ToString() }, Actor);
            Assert.Equal("Ann Lee", doc.Consultant);

            var supportCase = await repo.CreateCaseAsync(new SupportCase { AccountName = "Contoso", ShortDescription = "Help", AssignedUserId = bob.Id.ToString() }, Actor);
            Assert.Equal("Bob Day", supportCase.AssignedUser);
            supportCase.AssignedUserId = ann.Id.ToString();
            Assert.Equal("Ann Lee", (await repo.UpdateCaseAsync(supportCase.Id, supportCase, Actor))!.AssignedUser);

            var activity = await repo.CreateActivityAsync(new AccountActivity
            {
                AccountId = accountId.ToString(), Type = "Call", Date = "2026-12-01", Summary = "Catch-up", FollowUpOwnerUserId = bob.Id.ToString(), FollowUpOwner = "ignored",
            }, Actor);
            Assert.Equal(("Bob Day", bob.Id.ToString()), (activity!.FollowUpOwner, activity.FollowUpOwnerUserId));

            db.ChangeTracker.Clear();
            Assert.Equal("Ann Lee", (await repo.GetProjectsAsync()).Single().Consultant);
            Assert.Equal("", (await repo.GetTasksAsync()).Single(t => t.Id == task.Id).AssignedUserId);
            Assert.Equal(ann.Id.ToString(), (await repo.GetDocumentsAsync()).Single().ConsultantUserId);
            Assert.Equal(ann.Id.ToString(), (await repo.GetCasesAsync()).Single().AssignedUserId);
            // The stored name follows the user, so anything reading the text column still sees who it is
            Assert.Equal("Bob Day", (await db.AccountActivities.SingleAsync()).FollowUpOwner);

            // A follow-up owner typed before db/098 that matched nobody stays while it's sent back unchanged, and goes when cleared
            var old = await db.AccountActivities.SingleAsync();
            (old.FollowUpOwner, old.FollowUpOwnerUserId) = ("Someone Else", null);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            var shown = (await repo.GetActivitiesAsync(null, null)).Single();
            Assert.Equal(("Someone Else", null), (shown.FollowUpOwner, shown.FollowUpOwnerUserId));
            Assert.Equal(("Lee Lead", Actor), (shown.AuthorName, shown.AuthorEmail));
            shown.Summary = "Edited";
            Assert.Equal("Someone Else", (await repo.UpdateActivityAsync(shown.Id, shown, Actor))!.FollowUpOwner);
            shown.FollowUpOwner = "";
            Assert.Null((await repo.UpdateActivityAsync(shown.Id, shown, Actor))!.FollowUpOwner);

            // A document doesn't start with a maker whose team doesn't do projects
            (await db.Users.SingleAsync(u => u.Email == Actor)).TeamName = "Customer Journey";
            await db.SaveChangesAsync();
            Assert.Equal("", (await repo.CreateDocumentAsync(new SamDocument { DocumentName = "Plan", AccountId = accountId.ToString() }, Actor)).Consultant);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
