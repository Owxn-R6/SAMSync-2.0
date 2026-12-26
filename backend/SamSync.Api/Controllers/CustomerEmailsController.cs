using System.Net.Http.Json;
using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Data;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Auth;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

/// <summary>
/// Direct plain-text customer email dispatch through the notification engine, with automatic
/// <c>Email</c> activity logging in <c>samsync.account_activities</c> and suppression enforcement.
/// </summary>
[ApiController]
[Route("api/customer-emails")]
[Authorize]
public sealed class CustomerEmailsController(
    IServiceProvider services,
    IConfiguration config,
    IHttpClientFactory httpClientFactory,
    IAuthorizationService authService,
    ILogger<CustomerEmailsController> logger) : ControllerBase
{
    public const string SentAction = "CustomerEmailSent";
    public const int SendsPerHour = 30;
    private const int MaxTotalRecipients = 200;
    private const int MaxSubjectLength = 200;
    private const int MaxBodyLength = 10000;
    private const int MaxEngineBodyLength = 12000;
    private const int MaxActivityTextLength = 2000;
    private const string ServiceNowRefused = "Refused: Sync never sends to ServiceNow";

    public sealed record SendRequest(
        Guid? AccountId,
        Guid[]? ToContactIds,
        Guid[]? CcContactIds,
        Guid[]? CcUserIds,
        string[]? AdditionalToEmails,
        string? Subject,
        string? Body,
        Guid? TemplateId,
        bool ReplyToSender = true,
        bool IncludeUnsubscribeLink = false);

    public sealed record SkippedRecipient(Guid? ContactId, string Name, string Reason);
    public sealed record FailedAccount(Guid AccountId, string AccountName, string Reason);

    private string ActorEmail => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    [HttpGet("status")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var isDemo = services.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true };
        if (isDemo)
        {
            var hasDemoDb = services.GetService<PlatformDbContext>() is not null;
            return Ok(new
            {
                canSend = hasDemoDb,
                smtpConfigured = false,
                isDemo = true,
                simulated = true,
                reason = hasDemoDb ? (string?)null : "Direct email sending requires a demo database.",
            });
        }

        var hasLiveDb = services.GetLivePlatformDb() is not null;
        var baseUrl = config["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');

        var smtpConfigured = false;
        var engineReachable = false;
        if (!string.IsNullOrEmpty(baseUrl))
        {
            (engineReachable, smtpConfigured) = await ProbeEngineAsync(baseUrl, ct);
        }

        string? reason = null;
        if (!hasLiveDb) reason = "Direct email sending requires a live database.";
        else if (string.IsNullOrEmpty(baseUrl)) reason = "Notification engine is not configured.";
        else if (!engineReachable) reason = "Notification engine could not be reached.";
        else if (!smtpConfigured) reason = "No SMTP email connection is switched on in the Admin console.";

        return Ok(new
        {
            canSend = reason is null,
            smtpConfigured,
            isDemo = false,
            simulated = false,
            reason,
        });
    }

    [HttpGet("recipients")]
    [Authorize(Policy = AuthorizationPolicies.AccountsRead)]
    public async Task<IActionResult> Recipients([FromQuery] Guid? accountId, CancellationToken ct)
    {
        var db = services.GetService<PlatformDbContext>();
        if (db is null)
        {
            if (accountId.HasValue && services.GetService<ISamSyncRepository>() is { } repo)
            {
                var targetAccountId = accountId.Value.ToString();
                var fallbackContacts = (await repo.GetContactsAsync(ct))
                    .Where(c => string.Equals(c.AccountId, targetAccountId, StringComparison.OrdinalIgnoreCase));
                return Ok(new
                {
                    contacts = fallbackContacts.Select(c => new
                    {
                        contactId = c.Id,
                        fullName = c.FullName,
                        email = c.Email,
                        hasValidEmail = TryNormalizeEmail(c.Email, out _),
                        isSuppressed = false,
                        isLeadContact = c.IsLeadContact,
                        applicationRole = c.ApplicationRole,
                    }),
                    staffUsers = Array.Empty<object>(),
                });
            }

            return Ok(new { contacts = Array.Empty<object>(), staffUsers = Array.Empty<object>() });
        }

        var isDemo = services.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true };

        object[] contactsResult = [];
        if (accountId.HasValue)
        {
            var rows = await (
                from c in db.Contacts.AsNoTracking()
                join a in db.Accounts.AsNoTracking() on c.AccountId equals a.Id
                where c.AccountId == accountId.Value && c.ArchivedAt == null && c.AnonymisedAt == null && a.ArchivedAt == null
                orderby c.IsLeadContact descending, c.FullName
                select new
                {
                    c.Id,
                    c.FullName,
                    c.Email,
                    c.IsLeadContact,
                    c.JobRole,
                }).ToListAsync(ct);

            var validAddresses = rows
                .Select(r => TryNormalizeEmail(r.Email, out var email) ? email : null)
                .Where(e => e is not null)
                .Cast<string>()
                .Distinct()
                .ToList();

            var suppressed = validAddresses.Count == 0
                ? []
                : await MailingListController.SuppressedAsync(db, validAddresses, ct);

            contactsResult = rows.Select(r =>
            {
                var valid = TryNormalizeEmail(r.Email, out var email);
                return (object)new
                {
                    contactId = r.Id,
                    fullName = r.FullName,
                    email = r.Email,
                    hasValidEmail = valid,
                    isSuppressed = valid && suppressed.Contains(email),
                    isLeadContact = r.IsLeadContact,
                    applicationRole = r.JobRole,
                };
            }).ToArray();
        }

        var users = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null && u.AnonymisedAt == null)
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToListAsync(ct);

        var staffUsers = users
            .Where(u => TryNormalizeEmail(u.Email, out var email) && !IsServiceNow(email))
            .Select(u => new { id = u.Id, fullName = u.FullName, email = u.Email.Trim() })
            .ToArray();

        return Ok(new { contacts = contactsResult, staffUsers });
    }

    [HttpPost("send")]
    [Authorize(Policy = AuthorizationPolicies.AccountsWrite)]
    public async Task<IActionResult> Send([FromBody] SendRequest req, CancellationToken ct)
    {
        var isDemo = services.GetService<ActiveDataMode>() is { IsResolved: true, IsDemo: true };
        var db = isDemo ? services.GetService<PlatformDbContext>() : services.GetLivePlatformDb();
        if (db is null)
        {
            return Conflict(new { error = isDemo ? "Direct email sending requires a demo database." : "Direct email sending requires a live database." });
        }

        var canMailingList = (await authService.AuthorizeAsync(User, AuthorizationPolicies.MailingListsExport)).Succeeded;

        var subject = req.Subject?.Trim() ?? string.Empty;
        if (subject.Length is 0 or > MaxSubjectLength || subject.Contains('\r') || subject.Contains('\n'))
        {
            return BadRequest(new { error = $"Subject is required and must be {MaxSubjectLength} characters or fewer." });
        }

        var body = req.Body?.Trim() ?? string.Empty;
        if (body.Length is 0 or > MaxBodyLength)
        {
            return BadRequest(new { error = $"Body is required and must be {MaxBodyLength} characters or fewer." });
        }

        var toContactIds = (req.ToContactIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        var ccContactIds = (req.CcContactIds ?? []).Where(id => id != Guid.Empty && !toContactIds.Contains(id)).Distinct().ToList();
        var ccUserIds = (req.CcUserIds ?? []).Where(id => id != Guid.Empty).Distinct().ToList();
        var rawAdditional = (req.AdditionalToEmails ?? []).Where(e => !string.IsNullOrWhiteSpace(e)).ToList();

        if (toContactIds.Count + ccContactIds.Count + ccUserIds.Count + rawAdditional.Count > MaxTotalRecipients)
        {
            return BadRequest(new { error = $"You can target up to {MaxTotalRecipients} recipients at once." });
        }

        var additionalEmails = new List<string>();
        foreach (var raw in rawAdditional)
        {
            if (!TryNormalizeEmail(raw, out var addr))
            {
                return BadRequest(new { error = "Every additional recipient email must be a valid email address." });
            }
            if (IsServiceNow(addr))
            {
                return BadRequest(new { error = ServiceNowRefused });
            }
            if (!additionalEmails.Contains(addr, StringComparer.OrdinalIgnoreCase))
            {
                additionalEmails.Add(addr);
            }
        }

        if (req.AccountId.HasValue && !await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == req.AccountId.Value && a.ArchivedAt == null, ct))
        {
            return BadRequest(new { error = "Account not found." });
        }

        var allContactIds = toContactIds.Concat(ccContactIds).Distinct().ToList();
        var contactRows = allContactIds.Count == 0
            ? []
            : await (
                from c in db.Contacts.AsNoTracking()
                join a in db.Accounts.AsNoTracking() on c.AccountId equals a.Id
                where allContactIds.Contains(c.Id) && c.ArchivedAt == null && c.AnonymisedAt == null && a.ArchivedAt == null
                select new ContactWithAccount(c, a)).ToListAsync(ct);

        if (req.AccountId.HasValue && contactRows.Any(x => x.Contact.AccountId != req.AccountId.Value))
        {
            return BadRequest(new { error = "Selected contacts must belong to the target account." });
        }

        var staffUsers = ccUserIds.Count == 0
            ? []
            : await db.Users.AsNoTracking()
                .Where(u => ccUserIds.Contains(u.Id) && u.IsActive && u.ArchivedAt == null && u.AnonymisedAt == null)
                .ToListAsync(ct);

        // Enforce ServiceNow guard across all targeted addresses before filtering suppressions
        foreach (var row in contactRows)
        {
            if (TryNormalizeEmail(row.Contact.Email, out var addr) && IsServiceNow(addr))
            {
                return BadRequest(new { error = ServiceNowRefused });
            }
        }

        var staffCc = new List<(string Email, string Name)>();
        foreach (var user in staffUsers)
        {
            if (!TryNormalizeEmail(user.Email, out var addr)) continue;
            if (IsServiceNow(addr)) return BadRequest(new { error = ServiceNowRefused });
            staffCc.Add((addr, user.FullName));
        }

        string? replyTo = null;
        if (req.ReplyToSender && TryNormalizeEmail(ActorEmail, out var actorAddress))
        {
            if (IsServiceNow(actorAddress)) return BadRequest(new { error = ServiceNowRefused });
            replyTo = actorAddress;
        }

        var candidateEmails = contactRows
            .Select(r => TryNormalizeEmail(r.Contact.Email, out var e) ? e : null)
            .Where(e => e is not null)
            .Cast<string>()
            .Concat(additionalEmails)
            .Distinct()
            .ToList();

        var suppressed = candidateEmails.Count == 0
            ? []
            : await MailingListController.SuppressedAsync(db, candidateEmails, ct);

        var skipped = new List<SkippedRecipient>();
        var contactLookup = contactRows.ToDictionary(r => r.Contact.Id);

        var deliverableToByAccount = new Dictionary<Guid, List<(SharedContact Contact, string Email, SharedAccount Account)>>();
        var deliverableCcByAccount = new Dictionary<Guid, List<(SharedContact Contact, string Email, SharedAccount Account)>>();

        foreach (var id in toContactIds)
        {
            if (!contactLookup.TryGetValue(id, out var row))
            {
                skipped.Add(new SkippedRecipient(id, "Unknown contact", "Contact not found"));
                continue;
            }
            if (!TryNormalizeEmail(row.Contact.Email, out var email))
            {
                skipped.Add(new SkippedRecipient(row.Contact.Id, row.Contact.FullName, "Invalid email"));
                continue;
            }
            if (suppressed.Contains(email))
            {
                skipped.Add(new SkippedRecipient(row.Contact.Id, row.Contact.FullName, MailingListController.Unsubscribed));
                continue;
            }
            if (!deliverableToByAccount.TryGetValue(row.Account.Id, out var list))
            {
                list = [];
                deliverableToByAccount[row.Account.Id] = list;
            }
            list.Add((row.Contact, email, row.Account));
        }

        foreach (var id in ccContactIds)
        {
            if (!contactLookup.TryGetValue(id, out var row))
            {
                skipped.Add(new SkippedRecipient(id, "Unknown contact", "Contact not found"));
                continue;
            }
            if (!TryNormalizeEmail(row.Contact.Email, out var email))
            {
                skipped.Add(new SkippedRecipient(row.Contact.Id, row.Contact.FullName, "Invalid email"));
                continue;
            }
            if (suppressed.Contains(email))
            {
                skipped.Add(new SkippedRecipient(row.Contact.Id, row.Contact.FullName, MailingListController.Unsubscribed));
                continue;
            }
            if (!deliverableCcByAccount.TryGetValue(row.Account.Id, out var list))
            {
                list = [];
                deliverableCcByAccount[row.Account.Id] = list;
            }
            list.Add((row.Contact, email, row.Account));
        }

        var deliverableAdditional = new List<string>();
        foreach (var addr in additionalEmails)
        {
            if (suppressed.Contains(addr))
            {
                skipped.Add(new SkippedRecipient(null, "Additional recipient", MailingListController.Unsubscribed));
                continue;
            }
            deliverableAdditional.Add(addr);
        }

        var targetedAccountIds = contactRows.Select(r => r.Account.Id).Distinct().ToHashSet();
        if (req.AccountId.HasValue) targetedAccountIds.Add(req.AccountId.Value);

        var deliverableAccountIds = deliverableToByAccount.Keys.ToHashSet();
        if (req.AccountId.HasValue && deliverableAdditional.Count > 0)
        {
            deliverableAccountIds.Add(req.AccountId.Value);
        }
        else if (!req.AccountId.HasValue && deliverableAdditional.Count > 0 && targetedAccountIds.Count == 1)
        {
            deliverableAccountIds.Add(targetedAccountIds.Single());
        }

        if (deliverableAccountIds.Count == 0)
        {
            return BadRequest(new { error = "No deliverable recipients remain.", skipped });
        }

        var isMultiAccount = deliverableAccountIds.Count > 1 || (!req.AccountId.HasValue && targetedAccountIds.Count > 1);
        if (isMultiAccount)
        {
            if (!canMailingList)
            {
                return Forbid();
            }

            if (ccContactIds.Count > 0 || rawAdditional.Count > 0)
            {
                return BadRequest(new { error = "Cross-account CC contacts and additional recipient emails are not allowed in multi-account sends." });
            }
        }

        var includeUnsubscribeLink = isMultiAccount || req.IncludeUnsubscribeLink;
        string? siteUrl = null;
        byte[]? signingKey = null;
        if (includeUnsubscribeLink)
        {
            siteUrl = AccountLinks.SiteUrl(config);
            signingKey = config["AUTH_SIGNING_KEY"] is { Length: >= 32 } k ? Encoding.UTF8.GetBytes(k) : null;
            if (siteUrl is null || signingKey is null)
            {
                return Conflict(new { error = "Sync's web address or signing key isn't set, so no unsubscribe link can be made." });
            }
        }

        var actor = string.IsNullOrWhiteSpace(ActorEmail)
            ? null
            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == ActorEmail && u.IsActive && u.ArchivedAt == null, ct);

        var now = DateTimeOffset.UtcNow;
        var recentSends = actor is not null
            ? await db.AuditLogs.CountAsync(l => l.Action == SentAction && l.ActorUserId == actor.Id && l.OccurredAt > now.AddHours(-1), ct)
            : await db.AuditLogs.CountAsync(l => l.Action == SentAction && l.ActorUserId == null && l.OccurredAt > now.AddHours(-1), ct);
        if (recentSends >= SendsPerHour)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { error = $"You can send up to {SendsPerHour} customer emails an hour. Try again later." });
        }

        var engineBaseUrl = config["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
        if (!isDemo && string.IsNullOrEmpty(engineBaseUrl))
        {
            return Conflict(new { error = "Notification engine is not configured." });
        }

        var accountsById = (await db.Accounts.AsNoTracking()
            .Where(a => deliverableAccountIds.Contains(a.Id) && a.ArchivedAt == null)
            .ToListAsync(ct))
            .ToDictionary(a => a.Id);

        var platformByAccount = await LoadPlatformsAsync(db, deliverableAccountIds, ct);

        var todayDate = DateOnly.FromDateTime(now.UtcDateTime);
        var todayText = todayDate.ToString("yyyy-MM-dd");

        var sentAccountCount = 0;
        var sentRecipientCount = 0;
        var activityIds = new List<Guid>();
        var failed = new List<FailedAccount>();

        foreach (var accountId in deliverableAccountIds.OrderBy(id => accountsById.GetValueOrDefault(id)?.Name ?? string.Empty).ThenBy(id => id))
        {
            if (!accountsById.TryGetValue(accountId, out var account)) continue;

            var accountTo = deliverableToByAccount.GetValueOrDefault(accountId) ?? [];
            var accountCc = deliverableCcByAccount.GetValueOrDefault(accountId) ?? [];

            var toEmails = new List<string>();
            foreach (var (_, email, _) in accountTo)
            {
                if (!toEmails.Contains(email, StringComparer.OrdinalIgnoreCase)) toEmails.Add(email);
            }
            if (!isMultiAccount)
            {
                foreach (var email in deliverableAdditional)
                {
                    if (!toEmails.Contains(email, StringComparer.OrdinalIgnoreCase)) toEmails.Add(email);
                }
            }

            if (toEmails.Count == 0) continue;

            var ccEmails = new List<string>();
            foreach (var (_, email, _) in accountCc)
            {
                if (!toEmails.Contains(email, StringComparer.OrdinalIgnoreCase) &&
                    !ccEmails.Contains(email, StringComparer.OrdinalIgnoreCase))
                {
                    ccEmails.Add(email);
                }
            }
            foreach (var (email, _) in staffCc)
            {
                if (!toEmails.Contains(email, StringComparer.OrdinalIgnoreCase) &&
                    !ccEmails.Contains(email, StringComparer.OrdinalIgnoreCase))
                {
                    ccEmails.Add(email);
                }
            }

            var singleToName = accountTo.Count == 1 ? accountTo[0].Contact.FullName : null;
            var platform = platformByAccount.GetValueOrDefault(accountId);
            var resolvedSubject = Truncate(SubstitutePlaceholders(subject, account.Name, platform, singleToName, todayText), MaxSubjectLength);
            var resolvedBody = SubstitutePlaceholders(body, account.Name, platform, singleToName, todayText);

            var deliveredContactIds = accountTo.Select(x => x.Contact.Id)
                .Concat(accountCc.Select(x => x.Contact.Id))
                .Distinct()
                .ToList();

            Guid? exportId = null;
            var emailText = resolvedBody;
            if (includeUnsubscribeLink)
            {
                exportId = Guid.NewGuid();
                var unsubscribeUrl = $"{siteUrl}/unsubscribe#t={MakeUnsubscribeToken(signingKey!, isDemo, exportId.Value)}";
                var footer = $"\n\n---\nUnsubscribe from Sync mailing lists: {unsubscribeUrl}";
                var maxBodyWithFooter = MaxEngineBodyLength - footer.Length;
                if (emailText.Length > maxBodyWithFooter) emailText = emailText[..maxBodyWithFooter];
                emailText += footer;
            }

            bool delivered;
            string? failureReason;
            if (isDemo)
            {
                // Demo mode simulates delivery without contacting SMTP or the notification engine.
                delivered = true;
                failureReason = null;
                logger.LogInformation(
                    "Simulated demo customer email for account {AccountId} ({RecipientCount} recipients).",
                    accountId,
                    toEmails.Count + ccEmails.Count);
            }
            else
            {
                (delivered, failureReason) = await DispatchToEngineAsync(
                    engineBaseUrl!, toEmails, ccEmails, replyTo, resolvedSubject, emailText, ct);
            }

            if (!delivered)
            {
                failed.Add(new FailedAccount(accountId, account.Name, failureReason ?? "Delivery failed"));
                continue;
            }

            var totalOnEmail = toEmails.Count + ccEmails.Count;
            sentAccountCount++;
            sentRecipientCount += totalOnEmail;

            var attendeeParts = accountTo.Select(x => x.Contact.FullName)
                .Concat(accountCc.Select(x => x.Contact.FullName))
                .Concat(staffCc.Select(s => s.Name))
                .ToList();
            if (!isMultiAccount && deliverableAdditional.Count > 0)
            {
                attendeeParts.AddRange(deliverableAdditional);
            }

            var activity = new SamAccountActivity
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                ActivityType = "Email",
                ActivityDate = todayDate,
                Attendees = Truncate(string.Join(", ", attendeeParts.Distinct()), MaxActivityTextLength),
                Summary = Truncate($"Subject: {resolvedSubject}\n\n{resolvedBody}", MaxActivityTextLength),
                Outcome = isDemo
                    ? $"Simulated in demo mode ({totalOnEmail} recipient{(totalOnEmail == 1 ? "" : "s")})"
                    : $"Sent from Sync ({totalOnEmail} recipient{(totalOnEmail == 1 ? "" : "s")})",
                CreatedAt = now,
                CreatedByUserId = actor?.Id,
                UpdatedAt = now,
                UpdatedByUserId = actor?.Id,
                SourceApp = "samsync",
            };
            db.AccountActivities.Add(activity);

            foreach (var contactId in deliveredContactIds)
            {
                db.ActivityContacts.Add(new SamActivityContact
                {
                    ActivityId = activity.Id,
                    ContactId = contactId,
                });
            }

            if (exportId.HasValue)
            {
                db.AuditLogs.Add(new SharedAuditLog
                {
                    Id = exportId.Value,
                    ActorUserId = actor?.Id,
                    SourceApp = "samsync",
                    Action = MailingListController.ExportedAction,
                    EntitySchema = "shared",
                    EntityTable = "contacts",
                    OccurredAt = now,
                    DiffJson = JsonSerializer.Serialize(new
                    {
                        data = new { source = "DirectCustomerEmail", accountId, contactIds = deliveredContactIds },
                    }, JsonSerializerOptions.Web),
                });
            }

            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                ActorUserId = actor?.Id,
                SourceApp = "samsync",
                Action = SentAction,
                EntitySchema = "samsync",
                EntityTable = "account_activities",
                EntityId = activity.Id,
                OccurredAt = now,
                DiffJson = JsonSerializer.Serialize(new
                {
                    data = new
                    {
                        accountId,
                        templateId = req.TemplateId,
                        recipientCount = toEmails.Count,
                        ccCount = ccEmails.Count,
                        includeUnsubscribeLink,
                        simulated = isDemo,
                    },
                }, JsonSerializerOptions.Web),
            });

            activityIds.Add(activity.Id);
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }

        return Ok(new
        {
            sentAccountCount,
            sentRecipientCount,
            simulated = isDemo,
            activityIds,
            skipped,
            failed,
        });
    }

    private async Task<(bool Reachable, bool Configured)> ProbeEngineAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            using var req = CreateEngineRequest(HttpMethod.Get, $"{baseUrl}/api/customer-email");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var res = await httpClientFactory.CreateClient("customer-email").SendAsync(req, cts.Token);
            if (!res.IsSuccessStatusCode) return (false, false);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>(cts.Token);
            var configured = body.TryGetProperty("configured", out var c) && c.ValueKind == JsonValueKind.True;
            return (true, configured);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogDebug("Customer email status probe failed: {Error}", ex.GetType().Name);
            return (false, false);
        }
    }

    private async Task<(bool Delivered, string? Reason)> DispatchToEngineAsync(
        string baseUrl,
        IReadOnlyList<string> to,
        IReadOnlyList<string> cc,
        string? replyTo,
        string subject,
        string text,
        CancellationToken ct)
    {
        try
        {
            using var req = CreateEngineRequest(HttpMethod.Post, $"{baseUrl}/api/customer-email");
            req.Content = JsonContent.Create(new { to, cc, replyTo, subject, text });
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(60));
            using var res = await httpClientFactory.CreateClient("customer-email").SendAsync(req, cts.Token);
            if (!res.IsSuccessStatusCode)
            {
                return (false, $"Notification engine returned HTTP {(int)res.StatusCode}");
            }

            var body = await res.Content.ReadFromJsonAsync<JsonElement>(cts.Token);
            var status = body.TryGetProperty("status", out var s) ? s.GetString() : null;
            var detail = body.TryGetProperty("detail", out var d) ? d.GetString() : null;
            return status == "Delivered"
                ? (true, null)
                : (false, detail ?? "Email delivery failed");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Customer email dispatch failed: {Error}", ex.GetType().Name);
            return (false, "Notification engine could not be reached");
        }
    }

    private HttpRequestMessage CreateEngineRequest(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        if (config[InternalKey.Setting]?.Trim() is { Length: > 0 } key)
        {
            req.Headers.Add(InternalKey.HeaderName, key);
        }
        return req;
    }

    private static async Task<Dictionary<Guid, string>> LoadPlatformsAsync(
        PlatformDbContext db,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken ct)
    {
        var profiles = await db.AccountProfiles.AsNoTracking()
            .Where(p => accountIds.Contains(p.AccountId) && p.PlatformLookupId != null)
            .Select(p => new { p.AccountId, PlatformLookupId = p.PlatformLookupId!.Value })
            .ToListAsync(ct);
        if (profiles.Count == 0) return [];

        var lookupIds = profiles.Select(p => p.PlatformLookupId).Distinct().ToList();
        var lookups = await db.LookupCatalog.AsNoTracking()
            .Where(l => lookupIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);

        var map = new Dictionary<Guid, string>();
        foreach (var p in profiles)
        {
            if (lookups.TryGetValue(p.PlatformLookupId, out var name) && !string.IsNullOrWhiteSpace(name))
            {
                map[p.AccountId] = name;
            }
        }
        return map;
    }

    private static string SubstitutePlaceholders(
        string text,
        string customerName,
        string? platform,
        string? contactName,
        string date)
    {
        var result = text.Replace("{{customerName}}", customerName, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(platform)) result = result.Replace("{{platform}}", platform, StringComparison.Ordinal);
        if (!string.IsNullOrWhiteSpace(contactName)) result = result.Replace("{{contactName}}", contactName, StringComparison.Ordinal);
        return result.Replace("{{date}}", date, StringComparison.Ordinal);
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private static string MakeUnsubscribeToken(byte[] key, bool isDemo, Guid exportId)
    {
        var payload = $"{(isDemo ? "d" : "l")}.{exportId:N}";
        var sig = Convert.ToBase64String(TokenKeys.Sign(key, TokenKeys.Unsubscribe, payload))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{payload}.{sig}";
    }

    private static bool TryNormalizeEmail(string? raw, out string normalized)
    {
        normalized = string.Empty;
        var trimmed = raw?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 320 || trimmed.Any(char.IsControl))
        {
            return false;
        }
        if (!MailAddress.TryCreate(trimmed, out var parsed) ||
            !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        normalized = parsed.Address.ToLowerInvariant();
        return true;
    }

    // KEEP IN STEP with NotificationTargets.IsServiceNow in SamSync.Notifications/NotificationChannels.cs
    private static bool IsServiceNow(string? email)
    {
        var value = email?.Trim() ?? string.Empty;
        var host = value[(value.LastIndexOf('@') + 1)..].TrimEnd('.').ToLowerInvariant();
        return host.EndsWith("service-now.com", StringComparison.Ordinal) ||
               host.EndsWith("servicenow.com", StringComparison.Ordinal) ||
               host.EndsWith("servicenowservices.com", StringComparison.Ordinal);
    }

    private sealed record ContactWithAccount(SharedContact Contact, SharedAccount Account);
}
