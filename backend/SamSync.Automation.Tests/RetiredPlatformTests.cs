using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>A connection of a platform Sync no longer knows (FlexeraDocs) may still be in the table.</summary>
public sealed class RetiredPlatformTests
{
    private const string InternalKey = "retired-key";

    [Fact]
    public async Task ItIsNeverPolled_AndNeverCountsAsFailing()
    {
        using var factory = new AutomationTestHostFactory(_ => throw new InvalidOperationException("no outbound call expected"), internalKey: InternalKey);
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            db.PlatformConnections.Add(new SharedPlatformConnection
            {
                Id = connId, PlatformType = "FlexeraDocs", ConnectionName = "Old release notes",
                BaseUrl = "https://docs.flexera.com", AuthMode = "None", IsEnabled = true,
            });
            db.ConnectionDatasets.Add(new SharedConnectionDataset
            {
                Id = dsId, ConnectionId = connId, DatasetKey = "release_notes", DisplayName = "Release notes",
                TargetSchema = "shared", TargetTable = "vendor_release_notes", PollingIntervalMinutes = 10,
            });
            await db.SaveChangesAsync();
        }
        var client = factory.CreateClient();
        async Task<JsonObject> Post(string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = body is null ? null : JsonContent.Create(body) };
            req.Headers.Add("X-Internal-Key", InternalKey);
            var res = await client.SendAsync(req);
            Assert.Equal(expected, res.StatusCode);
            return (await res.Content.ReadFromJsonAsync<JsonObject>())!;
        }

        Assert.Equal(0, (int?)(await Post("/api/connectors/poll-due"))["dueDatasetCount"]);
        Assert.Equal("Blocked", (string?)(await Post($"/api/connectors/datasets/{dsId}/poll"))["status"]);
        Assert.Equal("Blocked", (string?)(await Post($"/api/connectors/{connId}/test"))["status"]);
        await Post("/api/connectors/ingest",
            new { platformType = "FlexeraDocs", datasetKey = "release_notes", succeeded = true, records = Array.Empty<object>() },
            HttpStatusCode.BadRequest);

        using var check = factory.Services.CreateScope();
        var saved = check.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var connection = await saved.PlatformConnections.SingleAsync(c => c.Id == connId);
        Assert.Equal((0, "Closed"), (connection.ConsecutiveFailures, connection.CircuitState));
        Assert.Null((await saved.ConnectionDatasets.SingleAsync(d => d.Id == dsId)).LastPollStatus);
    }
}
