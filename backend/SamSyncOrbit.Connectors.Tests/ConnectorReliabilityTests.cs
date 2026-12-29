using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Adapters;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Connectors.Security;
using Xunit;

namespace SamSyncOrbit.Connectors.Tests;

/// <summary>Issue #672: the ServiceNow watermark, the response size cap and records with no id.</summary>
public sealed class ConnectorReliabilityTests
{
    private static readonly OutboundUrlValidator Validator =
        new(new Dns(), new ConfigurationBuilder().Build());

    private static ConnectorConnectionContext Ctx(string platform, string? metadata = null) => new(
        Guid.NewGuid(), platform, "https://demo.example.com", "BearerToken", null,
        new ConnectorCredentials(BearerToken: "tok"), metadata);

    private static string Case(string id, string at) => $$"""{"sys_id":"{{id}}","sys_updated_on":"{{at}}"}""";

    [Fact]
    public async Task ServiceNow_reads_both_records_of_one_second_and_rewinds_when_one_changes_while_paging()
    {
        // Page 1 is a and b (same second). a then changes and moves to the end, so c slides back to page 1 unread.
        var pages = new Queue<string[]>([
            [Case("a", "2026-12-01 10:00:00"), Case("b", "2026-12-01 10:00:00")],
            [Case("d", "2026-12-01 11:00:00"), Case("a", "2026-12-01 12:00:00")],
            []]);
        var adapter = new ServiceNowConnectorAdapter(Validator, new Factory(_ => $"{{\"result\":[{string.Join(",", pages.Dequeue())}]}}"));

        var result = await adapter.PollDatasetAsync(Ctx("ServiceNow"), new ConnectorPollRequest("cases", PageSize: 2));

        Assert.True(result.Succeeded);
        Assert.Equal(["a", "b", "d"], result.Records.Select(r => r.ExternalId));
        Assert.Contains("12:00:00", result.Records[0].PayloadJson);
        Assert.Equal("2026-12-01 10:00:00", result.NextWatermark);   // not 12:00, so c is read next time
    }

    [Fact]
    public async Task ServiceNow_reads_past_the_page_limit_until_it_passes_the_old_watermark()
    {
        var pages = new Queue<string>([Case("a", "2026-12-01 09:59:00"), Case("b", "2026-12-01 10:00:00"), Case("c", "2026-12-01 10:05:00"), Case("d", "2026-12-01 10:06:00")]);
        var adapter = new ServiceNowConnectorAdapter(Validator, new Factory(_ => $"{{\"result\":[{pages.Dequeue()}]}}"));

        var result = await adapter.PollDatasetAsync(Ctx("ServiceNow"),
            new ConnectorPollRequest("cases", Watermark: "2026-12-01 10:00:00", PageSize: 1, MaxPages: 1));

        Assert.Equal(["a", "b", "c"], result.Records.Select(r => r.ExternalId));
        Assert.Equal("2026-12-01 10:05:00", result.NextWatermark);
    }

    [Fact]
    public void Validated_clients_cap_the_response_size()
    {
        var uri = new ValidatedUriResult(new Uri("https://demo.example.com"), [IPAddress.Parse("198.51.100.25")], IPAddress.Parse("198.51.100.25"));
        using var client = Validator.CreateValidatedHttpClient(uri);
        Assert.Equal(32 * 1024 * 1024, client.MaxResponseContentBufferSize);
    }

    [Fact]
    public async Task A_too_large_response_is_a_failed_poll_that_says_so_without_any_data()
    {
        var adapter = new GenericRestOAuth2ConnectorAdapter(Validator, new Factory(_ => new string('s', 2 * 1024 * 1024), 1024 * 1024));

        var result = await adapter.PollDatasetAsync(Ctx("CustomRest"), new ConnectorPollRequest("records"));

        Assert.False(result.Succeeded);
        Assert.Equal("The response from demo.example.com was larger than 1 MB, so none of it was read.", result.Message);
    }

    [Fact]
    public async Task Generic_REST_skips_items_with_no_id_counts_them_and_warns_in_the_test()
    {
        var adapter = new GenericRestOAuth2ConnectorAdapter(Validator,
            new Factory(_ => """{"items":[{"id":"1"},{"name":"secret-name"},{"name":"other"}]}"""));

        var poll = await adapter.PollDatasetAsync(Ctx("CustomRest"), new ConnectorPollRequest("records"));
        var test = await adapter.TestConnectionAsync(Ctx("CustomRest", """{"endpointPath":"/api/records"}"""));

        Assert.Equal("1", Assert.Single(poll.Records).ExternalId);
        Assert.Contains("Skipped 2 item(s) with no id", poll.Message);
        Assert.True(test.Succeeded);
        Assert.StartsWith("2 of 3 item(s) have no id", Assert.Single(test.Preview!.Problems));
        Assert.Contains("Warning:", test.Message);
        Assert.DoesNotContain("secret-name", test.Message);
    }

    private sealed class Dns : IDnsResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct = default)
            => Task.FromResult(new[] { IPAddress.Parse("198.51.100.25") });
    }

    private sealed class Factory(Func<HttpRequestMessage, string> body, long? maxBytes = null) : HttpMessageHandler, IConnectorHttpClientFactory
    {
        public HttpClient CreateClient(ValidatedUriResult validatedUri, TimeSpan? timeout = null)
        {
            var client = new HttpClient(this, disposeHandler: false);
            if (maxBytes is { } max) client.MaxResponseContentBufferSize = max;
            return client;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body(request), Encoding.UTF8, "application/json")
            });
    }
}
