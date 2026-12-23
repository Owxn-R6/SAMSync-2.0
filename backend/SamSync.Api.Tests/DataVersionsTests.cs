using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SamSync.Api.Data;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #181: the change counters that let the app's background refresh skip lists that haven't changed.</summary>
public sealed class DataVersionsTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");

    [Fact]
    public void Every_counted_table_exists()
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase($"dv-{Guid.NewGuid():N}").Options;
        using var db = new PlatformDbContext(options);
        var tables = db.Model.GetEntityTypes().Select(e => $"{e.GetSchema()}.{e.GetTableName()}").ToHashSet();
        Assert.All(PostgresSamSyncRepository.ListTables.Values.SelectMany(t => t), t => Assert.Contains(t, tables));
    }

    [Fact]
    public async Task Without_postgres_the_versions_are_unknown_so_the_app_reloads_everything()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "ReadOnly");
        var body = await client.GetFromJsonAsync<JsonElement>("/api/data-versions");
        Assert.Equal(JsonValueKind.Null, body.GetProperty("lists").ValueKind);
    }

    [Fact]
    public async Task A_write_moves_only_the_lists_that_read_that_table_on_real_postgres()
    {
        if (Server is null) { NotSkippedInCi(); return; }
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options;
            await using (var setup = new PlatformDbContext(options)) await setup.Database.EnsureCreatedAsync();

            var before = await Versions(options);
            Assert.Equal(PostgresSamSyncRepository.ListTables.Keys.Order(), before.Keys.Order());

            await using (var write = new PlatformDbContext(options))
            {
                write.TimelineNotes.Add(new SharedTimelineNote { Id = Guid.NewGuid(), EntityId = Guid.NewGuid(), Body = "hello" });
                await write.SaveChangesAsync();
            }

            // Write counters reach the statistics a moment after the writing connection closes.
            var after = before;
            for (var i = 0; i < 50 && after["notes"] == before["notes"]; i++)
            {
                await Task.Delay(200);
                after = await Versions(options);
            }
            Assert.NotEqual(before["notes"], after["notes"]);
            Assert.All(before.Keys.Where(k => k != "notes"), k => Assert.Equal(before[k], after[k]));
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    [Fact]
    public async Task The_list_cache_picks_up_a_change_from_another_writer_on_real_postgres()
    {
        if (Server is null) { NotSkippedInCi(); return; }
        var name = $"samsync_test_{Guid.NewGuid():N}";
        var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
        await Execute(Server, $"CREATE DATABASE {name}");
        try
        {
            await Execute(connection, "CREATE EXTENSION citext");
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseSharedPostgres(connection).Options;
            await using (var setup = new PlatformDbContext(options)) await setup.Database.EnsureCreatedAsync();
            var cache = new ListCache(TimeProvider.System);
            async Task<int> CachedNotes()
            {
                await using var db = new PlatformDbContext(options);
                var repo = new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null);
                return (await cache.GetAsync("live", "notes", null, () => repo.GetDataVersionsAsync(), () => repo.GetNotesAsync(null, null))).Count;
            }

            Assert.Equal(0, await CachedNotes());
            // Like ORBIT or a sync job: straight into the table, nothing in SAMSync clears the cache
            await Execute(connection, "INSERT INTO shared.timeline_notes (id, entity_type, entity_id, source_app, body, attachments_json, created_at, updated_at) " +
                $"VALUES ('{Guid.NewGuid()}', 'Account', '{Guid.NewGuid()}', 'orbit', 'from elsewhere', '[]', now(), now())");

            var seen = 0;
            for (var i = 0; i < 50 && seen == 0; i++)
            {
                await Task.Delay(200);
                seen = await CachedNotes();
            }
            Assert.Equal(1, seen);
        }
        finally
        {
            await Execute(Server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    // CI sets SAMSYNC_TEST_PG for this job; if that ever goes, fail there rather than pass without running
    private static void NotSkippedInCi() => Assert.Null(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));

    private static async Task<IReadOnlyDictionary<string, long>> Versions(DbContextOptions<PlatformDbContext> options)
    {
        await using var db = new PlatformDbContext(options);
        return (await new PostgresSamSyncRepository(db, new PostgresOutboxMessageBus(db), null).GetDataVersionsAsync())!;
    }

    private static async Task Execute(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
