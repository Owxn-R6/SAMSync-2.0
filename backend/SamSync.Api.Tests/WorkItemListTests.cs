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
/// Issue #34: the project, task, document and server lists look up only the accounts, projects and users they
/// reference. Names must still resolve, archived ones included, as they did with the whole-table loads.
/// </summary>
public sealed class WorkItemListTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Lists_resolve_names_in_memory()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseInMemoryDatabase($"work-items-{Guid.NewGuid():N}").Options;
        await using var db = new PlatformDbContext(options);
        await AssertListsResolveNames(db);
    }

    [Fact]
    public async Task Lists_resolve_names_on_real_postgres()
    {
        if (Server is null) return;
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options;
            await using var db = new PlatformDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await AssertListsResolveNames(db);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    private static async Task AssertListsResolveNames(PlatformDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var live = new SharedAccount { Id = Guid.NewGuid(), Name = "Contoso", IsActive = true };
        var gone = new SharedAccount { Id = Guid.NewGuid(), Name = "Fabrikam", IsActive = false, ArchivedAt = now };
        var unused = new SharedAccount { Id = Guid.NewGuid(), Name = "Unused", IsActive = true };
        var consultant = new SharedUser { Id = Guid.NewGuid(), FullName = "Casey Consultant", Email = "casey@example.test" };
        var reviewer = new SharedUser { Id = Guid.NewGuid(), FullName = "Riley Reviewer", Email = "riley@example.test", ArchivedAt = now };
        var project = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = gone.Id, ConsultantUserId = consultant.Id, ProjectName = "Healthcheck" };
        var archivedProject = new SamConsultancyProject { Id = Guid.NewGuid(), AccountId = live.Id, ProjectName = "Old work", ArchivedAt = now };
        db.Accounts.AddRange(live, gone, unused);
        db.Users.AddRange(consultant, reviewer);
        db.ConsultancyProjects.AddRange(project, archivedProject);
        db.ConsultancyTasks.AddRange(
            new SamConsultancyTask { Id = Guid.NewGuid(), ProjectId = archivedProject.Id, AssignedUserId = reviewer.Id, TaskName = "Linked" },
            new SamConsultancyTask { Id = Guid.NewGuid(), TaskName = "Unlinked" });
        db.Documents.Add(new SamDocumentEntity
        {
            Id = Guid.NewGuid(), AccountId = live.Id, ProjectId = project.Id, ConsultantUserId = consultant.Id, DocumentName = "Report",
            ReviewStatus = "Approved", ReviewSubmittedByUserId = consultant.Id, ReviewedByUserId = reviewer.Id,
        });
        db.MasterServers.AddRange(
            new SamMasterServer { Id = Guid.NewGuid(), AccountId = gone.Id, ServerName = "SRV-A" },
            new SamMasterServer { Id = Guid.NewGuid(), ServerName = "SRV-B" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

        var p = Assert.Single(await repo.GetProjectsAsync());
        Assert.Equal(("Fabrikam", "Casey Consultant"), (p.AccountName, p.Consultant));

        var tasks = (await repo.GetTasksAsync()).ToDictionary(t => t.TaskName);
        Assert.Equal(("Old work", "Riley Reviewer"), (tasks["Linked"].ProjectName, tasks["Linked"].AssignedTo));
        Assert.Equal((string.Empty, string.Empty), (tasks["Unlinked"].ProjectName, tasks["Unlinked"].AssignedTo));

        var d = Assert.Single(await repo.GetDocumentsAsync());
        Assert.Equal(("Contoso", "Healthcheck", "Casey Consultant"), (d.AccountName, d.ProjectName, d.Consultant));
        Assert.Equal(("Casey Consultant", "Riley Reviewer"), (d.Review!.SubmittedBy, d.Review.ReviewedBy));

        var servers = (await repo.GetServersAsync()).ToDictionary(s => s.ServerName);
        Assert.Equal(("Fabrikam", string.Empty), (servers["SRV-A"].AccountName, servers["SRV-B"].AccountName));

        // Create and update return just the saved server, with its account name
        var created = await repo.CreateServerAsync(new MasterServer { ServerName = "SRV-C", AccountId = live.Id.ToString() }, "casey@example.test");
        Assert.Equal(ServerMutationStatus.Success, created.Status);
        Assert.Equal(("SRV-C", "Contoso"), (created.Server!.ServerName, created.Server.AccountName));
        var edit = created.Server;
        edit.ServerName = "SRV-C2";
        var updated = await repo.UpdateServerAsync(edit.Id, edit, "casey@example.test");
        Assert.Equal(("SRV-C2", edit.Id, "Contoso"), (updated.Server!.ServerName, updated.Server.Id, updated.Server.AccountName));
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
