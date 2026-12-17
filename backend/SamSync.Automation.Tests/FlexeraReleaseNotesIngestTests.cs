using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Automation.Tests;

/// <summary>Release notes now come from the daily browser job (push-only), not the poller, which docs.flexera.com's firewall refuses.</summary>
public sealed class FlexeraReleaseNotesIngestTests
{
    private const string InternalKey = "flexera-rn-key";

    private static Guid Seed(AutomationTestHostFactory factory)
    {
        var connId = Guid.NewGuid();
        var dsId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.PlatformConnections.Add(new SharedPlatformConnection
        {
            Id = connId,
            PlatformType = "FlexeraDocs",
            ConnectionName = "Flexera release notes",
            BaseUrl = "https://docs.flexera.com",
            AuthMode = "None",
            IsEnabled = true,
        });
        db.ConnectionDatasets.Add(new SharedConnectionDataset
        {
            Id = dsId,
            ConnectionId = connId,
            DatasetKey = "release_notes",
            DisplayName = "Flexera release notes",
            TargetSchema = "shared",
            TargetTable = "vendor_release_notes",
            PollingIntervalMinutes = 10,
        });
        db.SaveChanges();
        return dsId;
    }

    private static object Page(string url, string hash) => new
    {
        externalId = url,
        payloadJson = JsonSerializer.Serialize(new
        {
            url,
            productSlug = "snow-license-manager",
            productName = "Snow License Manager",
            pageSlug = "snow-license-manager-26",
            title = "Snow License Manager 26",
            contentText = "26.4.0\nRelease date: 2026-11-25",
            contentHtml = "<h2>26.4.0</h2>",
            contentSha256 = hash,
        }),
    };

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object? body = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Add("X-Internal-Key", InternalKey);
        return await client.SendAsync(req);
    }

    [Fact]
    public async Task ReleaseNotes_ArePushedByTheJob_AndThePollerNeverCallsTheSite()
    {
        using var factory = new AutomationTestHostFactory(_ => throw new InvalidOperationException("no outbound call expected"), internalKey: InternalKey);
        var dsId = Seed(factory);
        var client = factory.CreateClient();

        var due = await (await PostAsync(client, "/api/connectors/poll-due")).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(0, (int?)due!["dueDatasetCount"]);

        const string url = "https://docs.flexera.com/release-notes/on-premises/snow-license-manager/snow-license-manager-26/";
        var res = await PostAsync(client, "/api/connectors/ingest", new
        {
            platformType = "FlexeraDocs",
            datasetKey = "release_notes",
            succeeded = true,
            message = "Saving release notes pages 1-1.",
            triggeredBy = "FlexeraReleaseNotesJob",
            records = new[] { Page(url, "aa") },
        });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        // A blocked run is recorded as a failure, and what was saved before stays.
        var blocked = await PostAsync(client, "/api/connectors/ingest", new
        {
            platformType = "FlexeraDocs",
            datasetKey = "release_notes",
            succeeded = false,
            message = "Flexera's site stopped serving pages after 1 of 115 (HTTP 403).",
            records = Array.Empty<object>(),
        });
        Assert.Equal(HttpStatusCode.OK, blocked.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var note = await db.VendorReleaseNotes.SingleAsync();
        Assert.Equal(url, note.Url);
        Assert.Equal("Snow License Manager", note.ProductName);
        var ds = await db.ConnectionDatasets.SingleAsync(d => d.Id == dsId);
        Assert.Equal("Failed", ds.LastPollStatus);
        Assert.Contains("HTTP 403", ds.LastError);
    }
}
