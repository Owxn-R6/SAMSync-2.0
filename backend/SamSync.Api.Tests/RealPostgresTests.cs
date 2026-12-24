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
/// Issues #27 and #28: what the in-memory provider can't show. Runs where SAMSYNC_TEST_PG names a throwaway server
/// (CI does); without it these pass having checked nothing.
/// </summary>
[Collection("Real PostgreSQL")]   // one at a time: roles belong to the whole server, so parallel db scripts race to create them
public sealed class RealPostgresTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public async Task Job_lock_lets_one_holder_in_at_a_time()
    {
        if (Server is null) return;
        var (first, second) = (new PostgresJobLock(Server), new PostgresJobLock(Server));
        var job = $"test:{Guid.NewGuid():N}";

        await using (var held = await first.AcquireAsync(job, wait: false, default))
        {
            Assert.NotNull(held);
            Assert.Null(await second.AcquireAsync(job, wait: false, default));
        }

        await using var next = await second.AcquireAsync(job, wait: true, default);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task Writes_with_their_outbox_rows_work_under_the_retrying_strategy_and_script_045_applies_twice()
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
            var accountId = Guid.NewGuid();
            db.Accounts.Add(new SharedAccount { Id = accountId, Name = "Contoso", IsActive = true });
            // The model maps renewal_products -> account_products -> products (#435), so the linked product has to exist
            var product = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Core" };
            var accountProduct = new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = accountId, ProductId = product.Id };
            db.AddRange(product, accountProduct);
            await db.SaveChangesAsync();
            var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);

            await repo.CreateRenewalAsync(new AccountRenewal
            {
                AccountId = accountId.ToString(), BillingSchedule = "Annual", DealLength = "1 Year",
                StartDate = "2027-01-01", EndDate = "2027-12-31", ApplicableProductIds = [accountProduct.Id.ToString()],
            }, "lead@example.test");
            await repo.CreateProjectAsync(new ConsultancyProject { AccountId = accountId.ToString(), ProjectName = "Healthcheck" }, "lead@example.test");

            Assert.Equal(1, await db.AccountRenewals.CountAsync());
            Assert.Equal(1, await db.OutboxEvents.CountAsync());

            // Two copies of a built-in rule: the script keeps the older as built-in and can run again
            foreach (var age in new[] { 2, 1 })
            {
                db.AutomationRules.Add(new PlatformAutomationRule
                {
                    Id = Guid.NewGuid(), Name = $"Copy {age}", JobKey = "a.job", TargetApp = "samsync", TriggerType = "Schedule",
                    IsBuiltIn = true, IsEnabled = true, CreatedAt = DateTimeOffset.UtcNow.AddDays(-age), UpdatedAt = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync();
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "045_one_built_in_rule_per_job.sql"));
            await Execute(connection, script);
            await Execute(connection, script);
            var builtIn = await db.AutomationRules.AsNoTracking().SingleAsync(r => r.IsBuiltIn);
            Assert.Equal("Copy 2", builtIn.Name);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    [Fact]
    public async Task Reference_mirror_moves_demo_references_off_a_seeded_duplicate_onto_the_live_row()
    {
        if (Server is null) return;
        var (liveName, demoName) = ($"samsync_live_{Guid.NewGuid():N}", $"samsync_demo_{Guid.NewGuid():N}");
        string Connection(string db) => new NpgsqlConnectionStringBuilder(Server) { Database = db, Pooling = false }.ConnectionString;
        PlatformDbContext Open(string db) => new(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(Connection(db)).Options);
        await Execute(Server, $"CREATE DATABASE {liveName}");
        await Execute(Server, $"CREATE DATABASE {demoName}");
        try
        {
            await using var live = Open(liveName);
            await using var demo = Open(demoName);
            foreach (var (db, name) in new[] { (live, liveName), (demo, demoName) })
            {
                await Execute(Connection(name), "CREATE EXTENSION citext");
                await db.Database.EnsureCreatedAsync();
                // What db/002 has and the EF model doesn't: the unique name (the model maps the foreign key since #435).
                await Execute(Connection(name), "ALTER TABLE shared.products ADD CONSTRAINT uq_products_product_name UNIQUE (product_name)");
            }
            var liveCore = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Core" };
            live.Products.Add(liveCore);
            await live.SaveChangesAsync();
            var seededCore = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Core" };
            var demoOnly = new SharedProduct { Id = Guid.NewGuid(), ProductName = "Demo only" };
            demo.Products.AddRange(seededCore, demoOnly);
            await demo.SaveChangesAsync();
            demo.AccountProducts.AddRange(
                new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), ProductId = seededCore.Id },
                new SharedAccountProduct { Id = Guid.NewGuid(), AccountId = Guid.NewGuid(), ProductId = demoOnly.Id });
            await demo.SaveChangesAsync();

            Assert.Equal(2, await DemoReferenceMirror.SyncAsync(live, demo));
            Assert.Equal(0, await DemoReferenceMirror.SyncAsync(live, demo));

            var products = await demo.Products.AsNoTracking().OrderBy(p => p.ProductName).Select(p => p.Id).ToListAsync();
            Assert.Equal([liveCore.Id, demoOnly.Id], products);
            var referenced = await demo.AccountProducts.AsNoTracking().Select(p => p.ProductId).ToListAsync();
            Assert.Equal(new[] { demoOnly.Id, liveCore.Id }.Order(), referenced.Order());
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {liveName} WITH (FORCE)");
            await Execute(Server, $"DROP DATABASE IF EXISTS {demoName} WITH (FORCE)");
        }
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SamSync.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
