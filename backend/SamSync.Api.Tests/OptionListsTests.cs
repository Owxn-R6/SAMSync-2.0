using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Models;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// Issue #488: managed service type, billing schedule and activity type come from lists admins edit. A value the list
/// offers is accepted, a retired one only while the record already had it. The real-PostgreSQL tests need SAMSYNC_TEST_PG.
/// </summary>
[Collection("Real PostgreSQL")]
public sealed class OptionListsTests
{
    private static string Server => TestEnvironment.Postgres;

    private static readonly Dictionary<string, IReadOnlyList<string>> Lists = new()
    {
        [OptionLists.ManagedServiceType] = ["Gold"],
        [OptionLists.BillingSchedule] = ["Monthly"],
        [OptionLists.ActivityType] = ["Lunch"],
    };

    [Fact]
    public void The_lists_offered_now_decide_what_is_accepted()
    {
        var account = new Account { Name = "Contoso", IsManagedService = true, ManagedServiceType = "Gold" };
        Assert.Empty(AccountFieldOptions.Validate(account, null, lists: Lists));
        account.ManagedServiceType = "Tier 1";   // a starting value, retired here
        Assert.Contains(nameof(Account.ManagedServiceType), AccountFieldOptions.Validate(account, null, lists: Lists).Keys);
        Assert.Empty(AccountFieldOptions.Validate(account, new Account { Name = "Contoso", IsManagedService = true, ManagedServiceType = "Tier 1" }, lists: Lists));

        Assert.Empty(AccountFieldOptions.ValidateRenewal(new AccountRenewal { BillingSchedule = "Monthly" }, new AccountRenewal(), lists: Lists));
        Assert.NotEmpty(AccountFieldOptions.ValidateRenewal(new AccountRenewal { BillingSchedule = "1 Year" }, new AccountRenewal(), lists: Lists));

        var activity = new AccountActivity { AccountId = "a", Type = "Lunch", Date = "2026-12-01", Summary = "s" };
        var types = Lists[OptionLists.ActivityType];
        Assert.Null(AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow, types));
        activity.Type = "Call";
        Assert.NotNull(AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow, types));
        Assert.Null(AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow, types, existingType: "Call"));
        Assert.Null(AccountItemValidation.ValidateActivity(activity, DateTimeOffset.UtcNow));   // no lists given: the starting values
    }

    [Fact]
    public async Task Script_092_seeds_the_lists_once_and_lifts_the_fixed_activity_type_check()
    {
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, """
                CREATE SCHEMA shared; CREATE SCHEMA samsync;
                CREATE TABLE shared.users (id uuid PRIMARY KEY);
                CREATE TABLE shared.accounts (id uuid PRIMARY KEY);
                CREATE TABLE samsync.lookup_catalog (
                    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), category text NOT NULL, code text NOT NULL, display_name text NOT NULL,
                    sort_order int NOT NULL DEFAULT 0, is_active boolean NOT NULL DEFAULT true, metadata_json jsonb NOT NULL DEFAULT '{}'::jsonb,
                    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
                    CONSTRAINT uq_lookup_catalog_category_code UNIQUE (category, code));
                INSERT INTO shared.accounts VALUES ('00000000-0000-0000-0000-000000000001');
                """);
            await Execute(connection, await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "039_account_activities.sql")));
            var script = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "db", "092_option_lists.sql"));
            await Execute(connection, script);
            await Execute(connection, "UPDATE samsync.lookup_catalog SET display_name = 'Phone', is_active = false WHERE category = 'ActivityType' AND code = 'call'");
            await Execute(connection, script);   // again: an admin's change survives

            Assert.Equal("ActivityType:7 BillingSchedule:2 ManagedServiceType:3", await Scalar(connection,
                "SELECT string_agg(category || ':' || n, ' ' ORDER BY category) FROM (SELECT category, count(*) n FROM samsync.lookup_catalog GROUP BY category) c"));
            await Execute(connection, """
                INSERT INTO samsync.account_activities (account_id, activity_type, activity_date, summary)
                VALUES ('00000000-0000-0000-0000-000000000001', 'Lunch', '2026-12-01', 'An added type saves');
                """);

            // KEEP IN STEP: the seed is the starting values the code falls back to
            await using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options);
            var offered = await OptionLists.OfferedAsync(db);
            foreach (var (category, _, seed) in OptionLists.All)
                Assert.Equal(category == OptionLists.ActivityType ? seed.Skip(1) : seed, offered[category]);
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

    private static async Task<string> Scalar(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (await cmd.ExecuteScalarAsync())?.ToString() ?? string.Empty;
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "db"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
