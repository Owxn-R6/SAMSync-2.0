using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.Auth;

/// <summary>
/// Issue #148: "set your password" links for new users and "reset your password" links, used by Sync's API and the admin console.
/// The token is 32 random bytes; only its SHA-256 is saved. A link works once, until it expires, and stops working when a newer
/// link is made for the same person or their password changes some other way. Using one signs out every session (session version).
/// Emails go through the notification engine's email connection (the one the rule builder's "Send an email" uses), sent at once and
/// never saved, because the link must only exist in the email. Passwords are never emailed.
/// </summary>
public static class AccountLinks
{
    public const string Reset = "reset";
    public const string Invite = "invite";
    public static readonly TimeSpan ResetLife = TimeSpan.FromHours(1);
    public static readonly TimeSpan InviteLife = TimeSpan.FromHours(72);
    /// <summary>Reset requests acted on per account per hour. The per-address limit is AuthRateLimits.Requests.</summary>
    public const int ResetsPerAccountPerHour = 3;
    public const string SiteUrlSetting = "SAMSYNC_SITE_URL";
    public const string DeadLink = "This link has expired or has already been used. Ask for a new one.";

    public sealed record SendResult(bool Sent, bool EmailConnected, string Detail, string? Link);

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim()))).ToLowerInvariant();

    /// <summary>Where links point: Sync's own configured address, never the request's Host header. Null when it isn't set in Azure.</summary>
    public static string? SiteUrl(IConfiguration config)
    {
        var configured = config[SiteUrlSetting]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(configured))
        {
            return string.IsNullOrEmpty(config["CONTAINER_APP_NAME"]) ? "http://localhost:5173" : null;
        }

        return Uri.TryCreate(configured, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? configured : null;
    }

    // In the fragment, so the token never reaches a server log or a Referer header
    public static string LinkUrl(string siteUrl, string token) => $"{siteUrl}/set-password#token={token}";

    /// <summary>A new link for an active account, replacing any unused one. Null for a retired or switched-off account.</summary>
    public static async Task<string?> IssueAsync(PlatformDbContext db, SharedUser user, string purpose, Guid? actorId, string sourceApp, CancellationToken ct)
    {
        if (!user.IsActive || user.ArchivedAt is not null) return null;

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now + (purpose == Invite ? InviteLife : ResetLife);
        db.PasswordLinks.RemoveRange(await db.PasswordLinks.Where(l => l.UserId == user.Id && l.UsedAt == null).ToListAsync(ct));
        db.PasswordLinks.Add(new SharedPasswordLink
        {
            Id = Guid.NewGuid(), UserId = user.Id, TokenHash = Hash(token), Purpose = purpose,
            CreatedByUserId = actorId, CreatedAt = now, ExpiresAt = expiresAt,
        });
        db.AuditLogs.Add(Audit(actorId, sourceApp, "PasswordLinkIssued", user.Id, new { purpose, expiresAt }, now));
        await db.SaveChangesAsync(ct);
        return token;
    }

    /// <summary>Makes a link and emails it. When it couldn't be emailed, the result carries the link so an Admin can pass it on.</summary>
    public static async Task<SendResult> SendLinkAsync(
        IServiceProvider services, PlatformDbContext db, SharedUser user, string purpose, Guid? actorId, string sourceApp, CancellationToken ct)
    {
        var site = SiteUrl(services.GetRequiredService<IConfiguration>());
        if (site is null) return new SendResult(false, false, $"Sync's web address ({SiteUrlSetting}) isn't set, so no link can be made.", null);

        var token = await IssueAsync(db, user, purpose, actorId, sourceApp, ct);
        if (token is null) return new SendResult(false, false, "This account is switched off or retired, so it can't have a link.", null);

        var link = LinkUrl(site, token);
        var (subject, text) = purpose == Invite ? InviteEmail(user.FullName, link) : ResetEmail(user.FullName, link);
        var result = await SendEmailAsync(services, user.Email, subject, text, ct);
        db.AuditLogs.Add(Audit(actorId, sourceApp, result.Sent ? "PasswordLinkEmailed" : "PasswordLinkEmailFailed", user.Id,
            new { purpose, detail = result.Detail }, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(ct);
        return result with { Link = result.Sent ? null : link };
    }

    /// <summary>
    /// Forgot password: what happens after the same answer has gone back, whether or not the email has an account.
    /// Unknown emails leave no trace, so the audit log never becomes a list of guesses at who works here.
    /// </summary>
    public static async Task ForgotPasswordAsync(IServiceProvider services, string email, string sourceApp, CancellationToken ct)
    {
        var db = services.GetLivePlatformDb();
        if (db is null) return;

        var now = DateTimeOffset.UtcNow;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email.Trim() && u.IsActive && u.ArchivedAt == null, ct);
        if (user is null) return;

        // shortcut: count then write isn't atomic, so requests at the same moment can pass it; the per-address limit still caps them.
        // Make it a single statement (like LoginLockout) if one address is ever seen sending many at once
        var recent = await db.AuditLogs.CountAsync(l => l.Action == "PasswordResetRequested" && l.EntityId == user.Id && l.OccurredAt > now.AddHours(-1), ct);
        if (recent >= ResetsPerAccountPerHour)
        {
            db.AuditLogs.Add(Audit(user.Id, sourceApp, "PasswordResetThrottled", user.Id, new { }, now));
            await db.SaveChangesAsync(ct);
            return;
        }

        db.AuditLogs.Add(Audit(user.Id, sourceApp, "PasswordResetRequested", user.Id, new { }, now));
        var result = await SendLinkAsync(services, db, user, Reset, user.Id, sourceApp, ct);
        if (result.Sent) return;

        // The person is waiting for an email that isn't coming: tell the Admins, without the link
        foreach (var adminId in await db.Users.AsNoTracking()
                     .Where(u => u.AppRole == Roles.Admin && u.IsActive && u.ArchivedAt == null).Select(u => u.Id).ToListAsync(ct))
        {
            db.Notifications.Add(new PlatformNotification
            {
                Id = Guid.NewGuid(), RecipientUserId = adminId, SourceApp = sourceApp == "admin" ? "platform" : sourceApp,
                EventType = "PasswordResetRequested", DedupeKey = $"pw-reset:{user.Id}:{adminId}:{now.ToUnixTimeSeconds()}",
                Title = $"Password reset requested: {user.FullName}",
                Message = $"{user.Email} asked to reset their password, but the reset email couldn't be sent: {result.Detail} " +
                          "Send them a reset link from Users in the admin console.",
                DeepLinkUrl = "/users", IsRead = false, DeliveryLogsJson = "[]", CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Runs <see cref="ForgotPasswordAsync"/> in the background, so the answer's timing doesn't say whether the account exists.</summary>
    public static void StartForgotPassword(IServiceProvider requestServices, string email, string sourceApp)
    {
        var scopes = requestServices.GetRequiredService<IServiceScopeFactory>();
        var logger = requestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AccountLinks));
        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                await ForgotPasswordAsync(scope.ServiceProvider, email, sourceApp, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "A forgot-password request failed.");
            }
        });
    }

    public static string ForgotPasswordAnswer(bool emailConnected) => emailConnected
        ? "If an account uses this email, we've sent it a link to choose a new password. The link works once, for an hour."
        : "Password reset emails aren't set up in Sync yet. If an account uses this email, Sync Admins have been told and can send you a reset link.";

    /// <summary>Sets the password from a link. Null when it worked, otherwise what to tell the person.</summary>
    public static async Task<string?> RedeemAsync(PlatformDbContext db, string? token, string? newPassword, string sourceApp, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200) return DeadLink;

        var hash = Hash(token);
        var now = DateTimeOffset.UtcNow;
        var link = await db.PasswordLinks.AsNoTracking().FirstOrDefaultAsync(l => l.TokenHash == hash, ct);
        if (link is null) return DeadLink;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == link.UserId, ct);
        var passwordSetAt = await db.LocalCredentials.AsNoTracking().Where(c => c.UserId == link.UserId)
            .Select(c => (DateTimeOffset?)c.PasswordUpdatedAt).FirstOrDefaultAsync(ct);
        if (link.UsedAt is not null || link.ExpiresAt <= now || user is null || !user.IsActive || user.ArchivedAt is not null ||
            passwordSetAt > link.CreatedAt)
        {
            db.AuditLogs.Add(Audit(null, sourceApp, "PasswordLinkRefused", link.UserId, new { purpose = link.Purpose, used = link.UsedAt is not null }, now));
            await db.SaveChangesAsync(ct);
            return DeadLink;
        }

        // The same rules as everywhere else; checked before the link is used up, so a weak password doesn't waste it
        var problem = PasswordRules.Problem(newPassword, user.FullName, user.Email);
        if (problem is not null) return problem;

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // Only one request can claim it, however many arrive at once
            var claimed = await db.PasswordLinks
                .Where(l => l.Id == link.Id && l.UsedAt == null && l.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsedAt, now), ct);
            if (claimed != 1) return DeadLink;

            var account = await db.Users.FirstAsync(u => u.Id == link.UserId, ct);
            var cred = await db.LocalCredentials.FirstOrDefaultAsync(c => c.UserId == link.UserId, ct);
            if (cred is null)
            {
                cred = new SharedLocalCredential { UserId = account.Id };
                db.LocalCredentials.Add(cred);
            }
            cred.PasswordHash = PasswordHashing.HashPassword(newPassword!);
            cred.MustChangePassword = false;
            cred.FailedAttempts = 0;
            cred.LockedUntil = null;
            cred.PasswordUpdatedAt = now;
            cred.UpdatedAt = now;
            account.SessionVersion++; // every existing session ends
            db.PasswordLinks.RemoveRange(await db.PasswordLinks.Where(l => l.UserId == account.Id && l.UsedAt == null).ToListAsync(ct));
            db.AuditLogs.Add(Audit(account.Id, sourceApp, "PasswordSetFromLink", account.Id, new { purpose = link.Purpose }, now));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return (string?)null;
        });
    }

    // Plain text only: no HTML, images or tracked links. KEEP the wording plain and say Sync
    public static (string Subject, string Text) ResetEmail(string name, string link) => ("Reset your password",
        $"Hello {name},\n\nSomebody asked to reset the password of your Sync account. To choose a new one, open this link within an hour:\n\n" +
        $"{link}\n\nThe link works once. If you didn't ask for it, you can ignore this email: your password hasn't changed.\n\nSync");

    public static (string Subject, string Text) InviteEmail(string name, string link) => ("Set your password",
        $"Hello {name},\n\nA Sync Admin has given you a Sync account. To choose your password, open this link within 3 days:\n\n" +
        $"{link}\n\nThe link works once. Your password also works in ORBIT. If you weren't expecting this, you can ignore this email.\n\nSync");

    public static (string Subject, string Text) DeclinedEmail(string name) => ("Your request for Sync access",
        $"Hello {name},\n\nA Sync Admin has looked at your request for access to Sync and hasn't approved it. " +
        "If you think you need access, speak to your manager.\n\nSync");

    /// <summary>Whether the notification engine has a switched-on email connection. Asked on every forgot-password, whatever the email.</summary>
    public static async Task<bool> EmailConnectedAsync(IServiceProvider services, CancellationToken ct)
    {
        try
        {
            using var request = EngineRequest(services, HttpMethod.Get, null);
            if (request is null) return false;
            using var cts = Linked(ct, 10);
            using var response = await Client(services).SendAsync(request, cts.Token);
            return response.IsSuccessStatusCode &&
                   (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).TryGetProperty("configured", out var c) && c.ValueKind == JsonValueKind.True;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>One email through the notification engine. Never throws for a delivery problem: the result says what happened.</summary>
    public static async Task<SendResult> SendEmailAsync(IServiceProvider services, string to, string subject, string text, CancellationToken ct)
    {
        try
        {
            using var request = EngineRequest(services, HttpMethod.Post, new { to, subject, text });
            if (request is null) return new SendResult(false, false, "The notification engine isn't set up (NOTIFY_ENGINE_URL).", null);
            // The engine tries a busy email server up to three times
            using var cts = Linked(ct, 60);
            using var response = await Client(services).SendAsync(request, cts.Token);
            if (!response.IsSuccessStatusCode) return new SendResult(false, true, $"The notification engine answered HTTP {(int)response.StatusCode}.", null);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var status = body.TryGetProperty("status", out var s) ? s.GetString() : null;
            var detail = body.TryGetProperty("detail", out var d) ? d.GetString() : null;
            var connected = body.TryGetProperty("configured", out var c) && c.ValueKind == JsonValueKind.True;
            return status == "Delivered"
                ? new SendResult(true, true, "Sent", null)
                : new SendResult(false, connected, connected ? $"The email server refused it: {detail}" : "No email connection is switched on in the Admin console.", null);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new SendResult(false, true, "The notification engine couldn't be reached.", null);
        }
    }

    private static HttpRequestMessage? EngineRequest(IServiceProvider services, HttpMethod method, object? body)
    {
        var config = services.GetRequiredService<IConfiguration>();
        var baseUrl = config["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl)) return null;
        var request = new HttpRequestMessage(method, $"{baseUrl}/api/account-email");
        if (body is not null) request.Content = JsonContent.Create(body);
        if (config[InternalKey.Setting]?.Trim() is { Length: > 0 } key) request.Headers.Add(InternalKey.HeaderName, key);
        return request;
    }

    private static HttpClient Client(IServiceProvider services) => services.GetRequiredService<IHttpClientFactory>().CreateClient("account-email");

    private static CancellationTokenSource Linked(CancellationToken ct, int seconds)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }

    private static SharedAuditLog Audit(Guid? actorId, string sourceApp, string action, Guid userId, object detail, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(), ActorUserId = actorId, SourceApp = sourceApp, Action = action, EntitySchema = "shared",
        EntityTable = "password_links", EntityId = userId, DiffJson = JsonSerializer.Serialize(detail), OccurredAt = at,
    };
}
