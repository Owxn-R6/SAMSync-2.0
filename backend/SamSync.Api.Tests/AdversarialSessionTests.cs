using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SamSync.Api.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>A password change signs out older sessions, a temporary password marks the session, and guesses lock the account.</summary>
public sealed class AdversarialSessionTests
{
    private const string SigningKey = "test-signing-key-at-least-32-chars-0123456789";
    private static readonly Guid UserId = Guid.NewGuid();

    private static ServiceProvider BuildServices(out IConfiguration config, bool mustChangePassword = false)
    {
        config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AUTH_SIGNING_KEY"] = SigningKey })
            .Build();

        var dbName = $"session-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddDbContext<PlatformDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<ApiClientAuthService>();
        services.AddAuthentication(SignedCookieAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SignedCookieAuthHandler>(SignedCookieAuthHandler.SchemeName, _ => { });

        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        db.Users.Add(new SharedUser { Id = UserId, FullName = "Consultant", Email = "consultant@example.test", AppRole = Roles.Consultant });
        db.LocalCredentials.Add(new SharedLocalCredential
        {
            UserId = UserId,
            PasswordHash = PasswordHashing.HashPassword("Old-Password-123!"),
            MustChangePassword = mustChangePassword,
            PasswordUpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
        });
        db.SaveChanges();
        return provider;
    }

    private static string Issue(ServiceProvider provider, IConfiguration config, bool rememberMe = false)
    {
        var issuing = new DefaultHttpContext { RequestServices = provider };
        SignedCookieAuthHandler.IssueSessionCookie(issuing, config, UserId, "consultant@example.test", rememberMe);
        return issuing.Response.Headers.SetCookie.ToString().Split(';')[0].Split('=', 2)[1];
    }

    private static async Task<ClaimsPrincipal?> Authenticate(ServiceProvider provider, string token, string path = "/api/accounts")
    {
        // Its own scope, like a real request: the authentication handler (and its result) is cached per scope.
        using var scope = provider.CreateScope();
        var request = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        request.Request.Path = path;
        request.Request.Headers.Cookie = $"{SignedCookieAuthHandler.CookieName}={token}";
        var result = await request.AuthenticateAsync(SignedCookieAuthHandler.SchemeName);
        return result.Succeeded ? result.Principal : null;
    }

    private static async Task SetPasswordUpdatedAt(ServiceProvider provider, DateTimeOffset at)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var cred = await db.LocalCredentials.SingleAsync();
        cred.PasswordUpdatedAt = at;
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_password_change_signs_out_older_sessions_but_not_the_new_one(bool rememberMe)
    {
        using var provider = BuildServices(out var config);
        var stolen = Issue(provider, config, rememberMe);
        Assert.NotNull(await Authenticate(provider, stolen));

        await SetPasswordUpdatedAt(provider, DateTimeOffset.UtcNow.AddSeconds(SessionCookieRules.ClockSkewSeconds + 2));
        Assert.Null(await Authenticate(provider, stolen));

        // The cookie change-password hands back still works, even if the change was stamped by a clock a little ahead.
        await SetPasswordUpdatedAt(provider, DateTimeOffset.UtcNow.AddSeconds(SessionCookieRules.ClockSkewSeconds - 1));
        Assert.NotNull(await Authenticate(provider, Issue(provider, config, rememberMe)));
    }

    [Fact]
    public async Task Signing_out_refuses_a_copy_of_the_cookie()
    {
        using var provider = BuildServices(out var config);
        var copied = Issue(provider, config);   // no version set, like a cookie issued before this existed
        Assert.NotNull(await Authenticate(provider, copied));

        await Act(provider, config, copied, c => c.Logout(default));

        Assert.Null(await Authenticate(provider, copied));
    }

    [Fact]
    public async Task Changing_the_password_refuses_the_old_cookie_at_once_and_hands_back_a_working_one()
    {
        using var provider = BuildServices(out var config);
        var old = Issue(provider, config);

        var response = await Act(provider, config, old, c => c.ChangePassword(new("Old-Password-123!", "Brand-New-Secret-456!"), default));

        Assert.Null(await Authenticate(provider, old));
        Assert.NotNull(await Authenticate(provider, response.Headers.SetCookie.ToString().Split(';')[0].Split('=', 2)[1]));
    }

    /// <summary>Calls AuthController as the person the cookie belongs to.</summary>
    private static async Task<HttpResponse> Act(ServiceProvider provider, IConfiguration config, string token, Func<AuthController, Task<IActionResult>> call)
    {
        using var scope = provider.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = (await Authenticate(provider, token))! };
        var controller = new AuthController(scope.ServiceProvider, config) { ControllerContext = new() { HttpContext = http } };
        Assert.IsType<OkObjectResult>(await call(controller));
        return http.Response;
    }

    [Fact]
    public async Task A_temporary_password_marks_the_session_for_MustChangePasswordMiddleware()
    {
        using var provider = BuildServices(out var config, mustChangePassword: true);
        var principal = await Authenticate(provider, Issue(provider, config));

        Assert.True(principal!.HasClaim(SignedCookieAuthHandler.MustChangePasswordClaim, "true"));
    }

    /// <summary>
    /// Twelve wrong guesses sent at the same moment are all counted, so the account locks at five.
    /// Needs PostgreSQL (the in-memory database can't run the single-statement count): set SAMSYNC_TEST_PG to a server's
    /// connection string, e.g. Host=localhost;Port=5433;Username=postgres. It makes and drops its own database. Skipped otherwise.
    /// </summary>
    [Fact]
    public async Task Guesses_at_the_same_moment_still_lock_the_account_at_five()
    {
        var server = Environment.GetEnvironmentVariable("SAMSYNC_TEST_PG");
        if (string.IsNullOrWhiteSpace(server))
        {
            return;
        }

        var dbName = $"samsync_lockout_{Guid.NewGuid():N}";
        await using (var admin = new Npgsql.NpgsqlConnection(server))
        {
            await admin.OpenAsync();
            await using var create = new Npgsql.NpgsqlCommand($"CREATE DATABASE {dbName}", admin);
            await create.ExecuteNonQueryAsync();
        }

        var cs = new Npgsql.NpgsqlConnectionStringBuilder(server) { Database = dbName, Pooling = false }.ConnectionString;
        PlatformDbContext Open() => new(new DbContextOptionsBuilder<PlatformDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options);
        try
        {
            await using (var db = Open())
            {
                // The columns of db/004_auth_credentials.sql that the count touches.
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE SCHEMA shared;
                    CREATE TABLE shared.local_credentials (user_id uuid PRIMARY KEY, password_hash text NOT NULL, must_change_password boolean NOT NULL DEFAULT false,
                        failed_attempts integer NOT NULL DEFAULT 0, locked_until timestamptz, last_login_at timestamptz,
                        password_updated_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now());
                    """);
                await db.Database.ExecuteSqlRawAsync("INSERT INTO shared.local_credentials (user_id, password_hash) VALUES ({0}, 'x')", UserId);
            }

            var now = DateTimeOffset.UtcNow;
            var tries = await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
            {
                await using var db = Open();
                return await LoginLockout.TryCountAttemptAsync(db, UserId, now, CancellationToken.None);
            }));

            Assert.Equal(LoginLockout.MaxFailedAttempts, tries.Count(t => t));
            await using (var db = Open())
            {
                var cred = await db.LocalCredentials.AsNoTracking().SingleAsync();
                Assert.Equal(LoginLockout.MaxFailedAttempts, cred.FailedAttempts);
                Assert.NotNull(cred.LockedUntil);
                // Once the lock runs out, tries are counted again.
                Assert.True(await LoginLockout.TryCountAttemptAsync(db, UserId, now.Add(LoginLockout.Duration), CancellationToken.None));
            }
        }
        finally
        {
            Npgsql.NpgsqlConnection.ClearAllPools();
            await using var admin = new Npgsql.NpgsqlConnection(server);
            await admin.OpenAsync();
            await using var drop = new Npgsql.NpgsqlCommand($"DROP DATABASE IF EXISTS {dbName} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
