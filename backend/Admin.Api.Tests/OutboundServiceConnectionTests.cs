using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Admin.Api.Tests;

/// <summary>Email, chat webhook and Azure OpenAI connections: what's refused, and that the secret never comes back.</summary>
public sealed class OutboundServiceConnectionTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Hook = "https://hooks.example.test/services/T000/sekret-token-9999";

    [Theory]
    [InlineData("Smtp", "smtp://mail.example.test:587", "alerts@example.test", null, HttpStatusCode.Created)]
    [InlineData("Smtp", "https://mail.example.test", "alerts@example.test", null, HttpStatusCode.BadRequest)]
    [InlineData("Smtp", "smtp://mail.example.test", null, null, HttpStatusCode.BadRequest)]
    [InlineData("CustomRest", "smtp://mail.example.test", null, null, HttpStatusCode.BadRequest)]
    [InlineData("NotificationWebhook", "https://hooks.example.test", null, Hook, HttpStatusCode.Created)]
    [InlineData("NotificationWebhook", Hook, null, null, HttpStatusCode.BadRequest)]
    [InlineData("OutgoingWebhook", "https://hooks.example.test", null, Hook, HttpStatusCode.Created)]
    [InlineData("OutgoingWebhook", Hook, null, null, HttpStatusCode.BadRequest)]
    [InlineData("OutgoingWebhook", "https://hooks.example.test", null, "http://hooks.example.test/plain", HttpStatusCode.BadRequest)]
    // Nothing is ever sent to ServiceNow
    [InlineData("OutgoingWebhook", "https://hooks.example.test", null, "https://acme.service-now.com/api/x", HttpStatusCode.BadRequest)]
    [InlineData("OutgoingWebhook", "https://acme.service-now.com", null, null, HttpStatusCode.BadRequest)]
    [InlineData("NotificationWebhook", "https://hooks.example.test", null, "https://acme.servicenowservices.com/api/x", HttpStatusCode.BadRequest)]
    [InlineData("AzureOpenAI", "https://name.openai.azure.com", "gpt", null, HttpStatusCode.Created)]
    [InlineData("AzureOpenAI", "https://evil.example.test", "gpt", null, HttpStatusCode.BadRequest)]
    public async Task Create_ChecksWhatEachNeeds(string type, string url, string? tenant, string? secret, HttpStatusCode expected)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "Admin");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");

        var response = await client.PostAsJsonAsync("/api/connections", new
        {
            platformType = type,
            displayName = type,
            baseUrl = url,
            tenantOrSiteKey = tenant,
            authMode = "None",
            credentials = secret is null ? null : new { apiKey = secret },
        });

        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain("sekret-token", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_new_webhook_address_cant_be_ServiceNow()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Demo-Role", "Admin");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");

        var response = await client.PutAsJsonAsync($"/api/connections/{Guid.NewGuid()}/credentials", new { apiKey = "https://acme.service-now.com/api/x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ServiceNow", await response.Content.ReadAsStringAsync());
    }
}
