using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SamSync.Api.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>A password change signs out older sessions, a temporary password only lets you choose your own, and guesses lock the account.</summary>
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
    public async Task A_temporary_password_only_reaches_the_sign_in_endpoints()
    {
        using var provider = BuildServices(out var config, mustChangePassword: true);
        var token = Issue(provider, config);

        Assert.Null(await Authenticate(provider, token, "/api/accounts"));
        Assert.Null(await Authenticate(provider, token, "/api/authx"));
        Assert.NotNull(await Authenticate(provider, token, "/api/auth/me"));
        Assert.NotNull(await Authenticate(provider, token, "/api/auth/change-password"));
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
