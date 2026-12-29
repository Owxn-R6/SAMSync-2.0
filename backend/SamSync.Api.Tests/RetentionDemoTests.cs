extern alias automation;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using Xunit;
using RetentionJob = automation::SamSync.Automation.RetentionJob;

namespace SamSync.Api.Tests;

/// <summary>Issue #681: the nightly job also runs on the demo database, with the live database's switches.</summary>
[Collection("Real PostgreSQL")]
public sealed class RetentionDemoTests(ScriptedDatabase databases) : IClassFixture<ScriptedDatabase>
{
    [Fact]
    public async Task The_job_cleans_the_demo_database_with_the_live_switches()
    {
        var (live, demo) = (await databases.NewAsync(), await databases.NewAsync());
        // The same old declined request in both; only the live database has a switch on
        const string Seed = """
            INSERT INTO shared.access_requests (full_name, email, status, reviewed_at) VALUES ('Ann Asker', 'ann@example.test', 'Declined', now() - interval '100 days');
            """;
        await Sql.Exec(live, Seed);
        await Sql.Exec(demo, Seed);
        await using var db = new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(live).Options);
        db.AppSettings.Add(new() { Key = Retention.SettingsKey, Value = """{"access_requests":{"enabled":true,"days":90}}""" });
        await db.SaveChangesAsync();

        await RetentionJob.RunAsync(db, demo, DateTimeOffset.UtcNow, default);

        foreach (var database in new[] { live, demo })
            Assert.Equal(0L, await Sql.Scalar(database, "SELECT count(*) FROM shared.access_requests WHERE full_name = 'Ann Asker'"));
    }
}
