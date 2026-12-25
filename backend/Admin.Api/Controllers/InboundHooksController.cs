using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Admin.Api.Auth;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

/// <summary>Calls per address per minute, before the secret is looked at, so guessing and flooding stay slow.</summary>
public sealed class InboundCallerLimiter
{
    public const int PerMinute = 120;

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    public bool TryTake(string address) => _limiter.AttemptAcquire(address).IsAcquired;

    /// <summary>Most audited rule + address pairs remembered at once, so a spread of addresses can't grow memory without end.</summary>
    public const int MaxRejectionKeys = 10_000;

    private readonly ConcurrentDictionary<(Guid Rule, string Address), DateTimeOffset> _lastRejectionAudit = new();

    /// <summary>
    /// A rejected call is audited at most once a minute per rule and address; the rest are only logged, or anyone
    /// could fill the audit table with wrong secrets.
    /// </summary>
    public bool ShouldAuditRejection(Guid ruleId, string address, DateTimeOffset now)
    {
        if (_lastRejectionAudit.Count >= MaxRejectionKeys)
        {
            foreach (var (key, at) in _lastRejectionAudit)
                if (now - at >= TimeSpan.FromMinutes(1)) _lastRejectionAudit.TryRemove(key, out _);
            // Still full means a flood from many addresses inside one minute: start again (it only lets an extra row through each)
            if (_lastRejectionAudit.Count >= MaxRejectionKeys) _lastRejectionAudit.Clear();
        }

        var audit = false;
        _lastRejectionAudit.AddOrUpdate((ruleId, address),
            _ => { audit = true; return now; },
            (_, last) =>
            {
                audit = now - last >= TimeSpan.FromMinutes(1);
                return audit ? now : last;
            });
        return audit;
    }
}

/// <summary>
/// Issue #292: the public endpoint of an "API call" rule. A thin pass-through: this app already proxies the rule
/// builder to the internal-only engine, which checks the secret and runs the rule. No cookie or user here, so it sits
/// outside /api (and its CSRF header rule).
/// </summary>
[ApiController]
[Route("hooks/automation")]
[AllowAnonymous]
public sealed class InboundHooksController(
    AdminAutoEngineClient autoClient,
    InboundCallerLimiter limiter,
    IServiceProvider serviceProvider,
    ILogger<InboundHooksController> logger) : ControllerBase
{
    [HttpPost("{id:guid}")]
    public async Task<IActionResult> Receive(Guid id, CancellationToken ct)
    {
        var address = AuthRateLimits.CallerAddress(HttpContext);
        if (!limiter.TryTake(address))
        {
            // Logged, not audited: a row per refused call would let a flood fill the audit table
            logger.LogWarning("Inbound call for rule {RuleId} from {Address} refused: too many calls.", id, address);
            Response.Headers.RetryAfter = "60";
            return StatusCode(StatusCodes.Status429TooManyRequests, new { error = "Too many calls. Try again in a minute." });
        }

        var (status, error, bytes) = await ForwardAsync(id, ct);
        if (error is null || limiter.ShouldAuditRejection(id, address, DateTimeOffset.UtcNow))
            await AuditAsync(id, status, error, bytes, address, ct);
        else
            logger.LogWarning("Inbound call for rule {RuleId} from {Address} rejected ({Status}): {Reason}", id, address, status, error);
        return error is null ? StatusCode(status, new { accepted = true }) : StatusCode(status, new { error });
    }

    private async Task<(int Status, string? Error, int Bytes)> ForwardAsync(Guid id, CancellationToken ct)
    {
        if (!Request.HasJsonContentType()) return (415, "Send application/json.", 0);
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || authorization.Length > 200)
            return (401, "Unknown endpoint or wrong secret.", 0);
        if (Request.ContentLength > InboundPayload.MaxBytes) return (413, "The payload is too large.", 0);

        // The length header can be missing or wrong, so the read is capped too
        var buffer = new byte[InboundPayload.MaxBytes + 1];
        var read = await Request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        if (read > InboundPayload.MaxBytes) return (413, "The payload is too large.", read);
        if (!autoClient.IsConfigured) return (503, "The automation engine is not available.", read);

        try
        {
            await autoClient.InboundCallJsonAsync(id, authorization["Bearer ".Length..].Trim(), Encoding.UTF8.GetString(buffer, 0, read), ct);
            return (202, null, read);
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return (ex.StatusCode, ErrorText(ex.ResponseBody), read);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Inbound call for rule {RuleId} could not reach the engine.", id);
            return (502, "The automation engine is not available.", read);
        }
    }

    private static string ErrorText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) return e.GetString()!;
        }
        catch (JsonException) { }
        return "The call was refused.";
    }

    private async Task AuditAsync(Guid id, int status, string? reason, int bytes, string address, CancellationToken ct)
    {
        var db = serviceProvider.GetService<PlatformDbContext>();
        if (db is null) return;

        try
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                SourceApp = "admin",
                Action = reason is null ? "AutomationInboundAccepted" : "AutomationInboundRejected",
                EntitySchema = "platform",
                EntityTable = "automation_rules",
                EntityId = id,
                // Never the payload or the secret
                DiffJson = JsonSerializer.Serialize(new { status, reason, bytes, address }),
                OccurredAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // An accepted call has already run: failing it now would make the caller send it again
            logger.LogError(ex, "Could not audit inbound call for rule {RuleId} ({Status}).", id, status);
        }
    }
}
