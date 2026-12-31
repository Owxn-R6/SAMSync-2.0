using Microsoft.AspNetCore.Hosting;
using SamSyncOrbit.SharedData.Auth;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SamSync.Api.Auth;
using SamSync.Api.Controllers;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>Issue #14: rate limits on the sign-in endpoints, API client secret lockout, and no email enumeration.</summary>
public sealed class AdversarialAuthAbuseTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("Production", null)]
    [InlineData("Staging", null)]
    [InlineData("Development", "ca-samsync-dev")] // Azure dev runs as Development
    public void Startup_without_a_database_is_refused_outside_local_development(string environment, string? containerAppName)
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("ConnectionStrings:Default", "");
            b.UseSetting("CONTAINER_APP_NAME", containerAppName);
        });

        var error = Assert.Throws<InvalidOperationException>(() => app.CreateClient());
        Assert.Contains("ConnectionStrings:Default must be set", error.Message);
    }

    [Fact]
    public async Task Local_development_still_starts_without_a_database()
    {
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:Default", "");
        });

        var res = await app.CreateClient().GetAsync("/api/auth/me");
        Assert.Equal(System.Net.HttpStatusCode.OK, res.StatusCode);
    }

    private async Task<HttpResponseMessage> PostAttachment(string fileName, string contentType, string dataUrl)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Dev-Role", "Consultant");
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        return await client.PostAsJsonAsync("/api/notes", new
        {
            entityType = "Account",
            entityId = "attachment-test",
            body = "x",
            attachments = new[] { new { id = "a1", fileName, contentType, dataUrl, fileSizeBytes = 1 } },
        });
    }

    [Theory]
    [InlineData("a.pdf", "application/pdf", "javascript:alert(1)")]
    [InlineData("a.pdf", "application/pdf", "https://example.com/a.pdf")]
    [InlineData("a.html", "text/html", "data:text/html;base64,PGI+")]
    [InlineData("a.svg", "image/svg+xml", "data:image/svg+xml;base64,PHN2Zz4=")]
    [InlineData("a.png", "image/png", "data:text/html;base64,PGI+")] // URL does not match the declared type
    [InlineData("a.exe", "image/png", "data:image/png;base64,iVBORw==")]
    [InlineData("../a.png", "image/png", "data:image/png;base64,iVBORw==")]
    [InlineData("a\u202Egnp.png", "image/png", "data:image/png;base64,iVBORw==")]
    [InlineData("a.png", "image/png", "data:image/png;base64,not base64!")]
    public async Task Unsafe_note_attachment_is_refused(string fileName, string contentType, string dataUrl)
        => Assert.Equal(HttpStatusCode.BadRequest, (await PostAttachment(fileName, contentType, dataUrl)).StatusCode);

    [Fact]
    public async Task Oversized_note_attachment_is_refused()
    {
        var dataUrl = "data:application/pdf;base64," + Convert.ToBase64String(new byte[5 * 1024 * 1024 + 1]);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAttachment("a.pdf", "application/pdf", dataUrl)).StatusCode);
    }

    [Theory]
    [InlineData("Shot.PNG", "image/png")]
    [InlineData("quote (v2).pdf", "application/pdf")]
    [InlineData("export.csv", "application/vnd.ms-excel")]
    public async Task Allowed_note_attachment_is_saved_with_its_real_size(string fileName, string contentType)
    {
        var res = await PostAttachment(fileName, contentType, $"data:{contentType};base64,iVBORw==");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var note = await res.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
        Assert.Equal(4, (long)note!["attachments"]![0]!["fileSizeBytes"]!);
    }

    private static int _nextAddress = 10;

    /// <summary>A client that looks like it comes from its own public address, so tests don't share a limit.</summary>
    private HttpClient ClientFromOwnAddress()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", $"203.0.113.{Interlocked.Increment(ref _nextAddress)}");
        return client;
    }

    [Fact]
    public async Task Sign_in_is_limited_per_address()
    {
        var client = ClientFromOwnAddress();
        for (var i = 0; i < AuthRateLimits.LoginPerMinute; i++)
        {
            var ok = await client.PostAsJsonAsync("/api/auth/login", new { email = "x@example.test", password = "wrong" });
            Assert.NotEqual(HttpStatusCode.TooManyRequests, ok.StatusCode);
        }

        var res = await client.PostAsJsonAsync("/api/auth/login", new { email = "x@example.test", password = "wrong" });
        Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
        Assert.True(res.Headers.Contains("Retry-After"));
        var body = await res.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("rate_limited", (string?)body!["code"]);

        // Somebody else, from another address, is not held up
        var other = await ClientFromOwnAddress().PostAsJsonAsync("/api/auth/login", new { email = "x@example.test", password = "wrong" });
        Assert.NotEqual(HttpStatusCode.TooManyRequests, other.StatusCode);
    }

    [Fact]
    public async Task Making_up_an_address_in_front_does_not_get_round_the_limit()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "SamSync");
        var real = $"198.51.100.{Interlocked.Increment(ref _nextAddress)}";
        for (var i = 0; i <= AuthRateLimits.RequestsPer10Minutes; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password")
            {
                Content = JsonContent.Create(new { email = "x@example.test" }),
            };
            // A different made-up address each time, then the one Azure's ingress saw, then a private hop
            req.Headers.Add("X-Forwarded-For", $"1.1.1.{i}, {real}, 10.0.0.5");
            var res = await client.SendAsync(req);
            if (i < AuthRateLimits.RequestsPer10Minutes)
            {
                Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
            }
            else
            {
                Assert.Equal(HttpStatusCode.TooManyRequests, res.StatusCode);
            }
        }
    }

    [Fact]
    public async Task Token_requests_are_limited()
    {
        var client = ClientFromOwnAddress();
        HttpResponseMessage? last = null;
        for (var i = 0; i <= AuthRateLimits.TokenPerMinute; i++)
        {
            last = await client.PostAsJsonAsync("/api/auth/token", new { client_id = "nope", client_secret = "nope" });
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
    }

    private static HttpRequestMessage WithCredentials(string id, string secret, bool basic = false)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/accounts");
        if (basic)
        {
            req.Headers.Authorization = new("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{id}:{secret}")));
        }
        else
        {
            req.Headers.Add("X-Client-Id", id);
            req.Headers.Add("X-Client-Secret", secret);
        }

        return req;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Made_up_client_credentials_are_limited_per_address_on_any_route(bool basic)
    {
        var client = ClientFromOwnAddress();
        for (var i = 0; i < ApiClientRateLimits.ClientCredentialsPerMinute; i++)
        {
            var res = await client.SendAsync(WithCredentials($"made-up-{basic}-{i}", "nope", basic));
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        var limited = await client.SendAsync(WithCredentials($"made-up-{basic}-last", "nope", basic));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task One_client_id_is_limited_across_addresses()
    {
        for (var i = 0; i < ApiClientRateLimits.ClientCredentialsPerMinute; i++)
        {
            var res = await ClientFromOwnAddress().SendAsync(WithCredentials("made-up-shared", "nope"));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
        }

        var limited = await ClientFromOwnAddress().SendAsync(WithCredentials("made-up-shared", "nope"));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task A_working_client_is_not_limited_and_revoking_it_still_works_at_once()
    {
        var entry = new SharedApiClient
        {
            Id = Guid.NewGuid(),
            Name = "Busy",
            ClientId = "sam_cli_busy",
            SecretHash = PasswordHashing.HashPassword("right"),
        };
        factory.Services.GetRequiredService<SamSync.Api.Data.InMemoryStore>().ApiClients.Add(entry);
        var client = ClientFromOwnAddress();
        for (var i = 0; i < ApiClientRateLimits.ClientCredentialsPerMinute * 2; i++)
        {
            var res = await client.SendAsync(WithCredentials("sam_cli_busy", "right"));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, res.StatusCode);
            Assert.NotEqual(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        entry.SecretHash = PasswordHashing.HashPassword("rotated");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(WithCredentials("sam_cli_busy", "right"))).StatusCode);
    }

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("203.0.113.9, 10.1.2.3", "203.0.113.9")]
    [InlineData("8.8.8.8, 203.0.113.9, 100.100.1.1, 172.16.0.4", "203.0.113.9")]
    [InlineData("203.0.113.9:51234", "203.0.113.9")]
    [InlineData("[2001:db8::1]:443, fd00::1", "2001:db8::1")]
    [InlineData("not-an-address, 192.168.1.1", "127.0.0.1")]
    [InlineData("", "127.0.0.1")]
    public void The_caller_is_the_right_most_public_address(string forwarded, string expected)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Loopback;
        if (forwarded.Length > 0)
        {
            http.Request.Headers["X-Forwarded-For"] = forwarded;
        }

        Assert.Equal(expected, AuthRateLimits.CallerAddress(http));
    }

    [Fact]
    public void Checking_against_nobody_never_matches()
    {
        Assert.False(PasswordHashing.VerifyAgainstNobody("anything"));
        Assert.False(PasswordHashing.VerifyAgainstNobody(null));
        Assert.False(PasswordHashing.VerifyAgainstNobody(""));
    }

    private static ServiceProvider BuildDb(out IConfiguration config)
    {
        config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AUTH_SIGNING_KEY"] = "test-signing-key-at-least-32-chars-0123456789" })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        var dbName = $"auth-abuse-{Guid.NewGuid():N}";
        services.AddDbContext<SamSyncDbContext>(o => o.UseInMemoryDatabase(dbName));
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task An_api_client_is_locked_after_repeated_wrong_secrets_even_with_the_right_one()
    {
        using var provider = BuildDb(out var config);
        const string secret = "sam_sec_right";
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            db.ApiClients.Add(new SharedApiClient
            {
                Id = Guid.NewGuid(),
                Name = "Test",
                ClientId = "sam_cli_test",
                SecretHash = PasswordHashing.HashPassword(secret),
            });
            await db.SaveChangesAsync();
        }

        var auth = new ApiClientAuthService(
            provider.GetRequiredService<IServiceScopeFactory>(), config, NullLogger<ApiClientAuthService>.Instance);

        Assert.NotNull(await auth.ValidateClientSecretAsync("sam_cli_test", secret, null));
        for (var i = 0; i < ApiClientAuthService.MaxSecretFailures; i++)
        {
            Assert.Null(await auth.ValidateClientSecretAsync("sam_cli_test", "wrong-" + i, null));
        }

        Assert.True(auth.IsSecretLockedOut("sam_cli_test", DateTimeOffset.UtcNow));
        Assert.Null(await auth.ValidateClientSecretAsync("sam_cli_test", secret, null));
        Assert.False(auth.IsSecretLockedOut("sam_cli_test", DateTimeOffset.UtcNow.Add(ApiClientAuthService.SecretLockoutDuration).AddSeconds(1)));
    }

    [Fact]
    public async Task A_right_secret_clears_earlier_wrong_ones()
    {
        using var provider = BuildDb(out var config);
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            db.ApiClients.Add(new SharedApiClient { Id = Guid.NewGuid(), Name = "T", ClientId = "sam_cli_a", SecretHash = PasswordHashing.HashPassword("right") });
            await db.SaveChangesAsync();
        }

        var auth = new ApiClientAuthService(
            provider.GetRequiredService<IServiceScopeFactory>(), config, NullLogger<ApiClientAuthService>.Instance);
        for (var i = 0; i < ApiClientAuthService.MaxSecretFailures - 1; i++)
        {
            await auth.ValidateClientSecretAsync("sam_cli_a", "wrong", null);
        }

        Assert.NotNull(await auth.ValidateClientSecretAsync("sam_cli_a", "right", null));
        await auth.ValidateClientSecretAsync("sam_cli_a", "wrong", null);
        Assert.False(auth.IsSecretLockedOut("sam_cli_a", DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task A_client_id_with_line_breaks_cannot_add_lines_to_the_log()
    {
        using var provider = BuildDb(out var config);
        var log = new LastLine();
        var auth = new ApiClientAuthService(provider.GetRequiredService<IServiceScopeFactory>(), config, log);
        var http = new DefaultHttpContext();
        http.Request.Headers.Authorization = "Basic " + Convert.ToBase64String("nobody\r\nfail: made up:wrong"u8);

        Assert.False((await auth.AuthenticateRequestAsync(http, "test")).Succeeded);

        Assert.Contains("nobody fail", log.Text);
        Assert.DoesNotContain('\n', log.Text);
    }

    private sealed class LastLine : ILogger<ApiClientAuthService>
    {
        public string Text { get; private set; } = "";
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Text = formatter(state, exception);
    }

    [Fact]
    public async Task Request_access_answers_the_same_whether_or_not_the_email_is_known()
    {
        using var provider = BuildDb(out var config);
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
            db.Users.Add(new SharedUser { Id = Guid.NewGuid(), FullName = "Known", Email = "known@example.test", AppRole = Roles.Consultant });
            db.AccessRequests.Add(new SharedAccessRequest { Id = Guid.NewGuid(), FullName = "Pending", Email = "pending@example.test", RequestedRole = Roles.ReadOnly, Status = "Pending" });
            await db.SaveChangesAsync();
        }

        async Task<(int Status, string Message)> Ask(string email)
        {
            using var scope = provider.CreateScope();
            var controller = new AuthController(scope.ServiceProvider, config);
            var result = await controller.RequestAccess(
                new AuthController.SubmitAccessRequest("Some One", email, null, Roles.Consultant, null), CancellationToken.None);
            var obj = Assert.IsAssignableFrom<ObjectResult>(result);
            var json = System.Text.Json.JsonSerializer.SerializeToNode(obj.Value)!.AsObject();
            return (obj.StatusCode ?? 200, (string)json["message"]!);
        }

        var known = await Ask("known@example.test");
        var pending = await Ask("pending@example.test");
        var fresh = await Ask("new@example.test");

        Assert.Equal(StatusCodes.Status202Accepted, fresh.Status);
        Assert.Equal(fresh, known);
        Assert.Equal(fresh, pending);
        Assert.Equal(AuthController.AccessRequestReceived, fresh.Message);

        using var check = provider.CreateScope();
        var rows = await check.ServiceProvider.GetRequiredService<SamSyncDbContext>().AccessRequests.CountAsync();
        Assert.Equal(2, rows); // only the new email added one
    }
}
