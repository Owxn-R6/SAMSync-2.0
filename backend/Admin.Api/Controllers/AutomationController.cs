using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/automation")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class AutomationController(
    AdminAutoEngineClient autoClient,
    IServiceProvider serviceProvider) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // The reason goes to the log; the page gets a fixed message, so engine addresses and internals stay on the server
    private const string EngineUnreachable = "The automation engine couldn't be reached. The admin console's log has the reason.";

    private string EngineFailedText(Exception ex)
    {
        serviceProvider.GetRequiredService<ILogger<AutomationController>>().LogWarning(ex, "An automation engine call failed.");
        return EngineUnreachable;
    }

    private ObjectResult EngineFailed(Exception ex) => StatusCode(StatusCodes.Status502BadGateway, new { error = EngineFailedText(ex) });

    public sealed record SaveAutomationRulePayload(
        string Name,
        string? Description,
        string? TargetApp,
        string? JobKey,
        string? TriggerType,
        int ScheduleIntervalMinutes,
        string? TriggerEventType,
        string? ConditionsJson,
        string? ActionsJson,
        bool IsEnabled,
        string? ScheduleCron = null,
        int? MaxRunsPerHour = null);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    [HttpGet("overview")]
    public async Task<IActionResult> GetOverview(CancellationToken ct)
    {
        // Issue #29: when the engine is down, show what the database has instead of answering 502
        string? engineError = null;
        if (autoClient.IsConfigured)
        {
            try
            {
                var rulesJson = await autoClient.GetRulesJsonAsync(ct) ?? "[]";
                var runsJson = await autoClient.GetRunsJsonAsync(ct) ?? "{}";

                using var rulesDoc = JsonDocument.Parse(rulesJson);
                using var runsDoc = JsonDocument.Parse(runsJson);

                var runsEl = runsDoc.RootElement.TryGetProperty("runs", out var r)
                    ? r.Clone()
                    : JsonDocument.Parse("[]").RootElement.Clone();
                var watermarksEl = runsDoc.RootElement.TryGetProperty("watermarks", out var w)
                    ? w.Clone()
                    : JsonDocument.Parse("[]").RootElement.Clone();

                return Ok(new
                {
                    engineConfigured = true,
                    rules = rulesDoc.RootElement.Clone(),
                    runs = runsEl,
                    watermarks = watermarksEl,
                });
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                engineError = EngineFailedText(ex);
            }
        }

        var db = serviceProvider.GetService<SamSyncDbContext>();
        if (db is null)
        {
            if (engineError is not null)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = engineError });
            }

            var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                return Ok(new
                {
                    engineConfigured = false,
                    rules = store.AutomationRules.OrderByDescending(r => r.IsBuiltIn).ThenBy(r => r.Name).ToList(),
                    runs = store.JobRuns.OrderByDescending(r => r.StartedAt).Take(40).ToList(),
                    watermarks = store.Watermarks.OrderBy(w => w.IntegrationName).ToList(),
                });
            }
        }

        var rules = await db.AutomationRules.AsNoTracking()
            .OrderByDescending(r => r.IsBuiltIn)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);
        var runs = await db.AutomationJobRuns.AsNoTracking()
            .OrderByDescending(r => r.StartedAt)
            .Take(40)
            .ToListAsync(ct);
        var watermarks = await db.SyncWatermarks.AsNoTracking()
            .OrderBy(w => w.IntegrationName)
            .ToListAsync(ct);

        return Ok(new
        {
            engineConfigured = autoClient.IsConfigured,
            engineReachable = autoClient.IsConfigured ? false : (bool?)null,
            engineError,
            rules,
            runs,
            watermarks,
        });
    }

    [HttpPost("rules")]
    public async Task<IActionResult> CreateRule([FromBody] SaveAutomationRulePayload payload, CancellationToken ct)
    {
        if (ValidateRulePayload(payload) is { } invalid) return BadRequest(new { error = invalid });
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is null)
            {
                var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
                var now = DateTimeOffset.UtcNow;
                var rule = new PlatformAutomationRule
                {
                    Id = Guid.NewGuid(),
                    Name = payload.Name.Trim(),
                    Description = payload.Description?.Trim() ?? string.Empty,
                    TargetApp = string.IsNullOrWhiteSpace(payload.TargetApp) ? "samsync" : payload.TargetApp.Trim(),
                    JobKey = payload.JobKey?.Trim() ?? "custom.rule",
                    TriggerType = string.IsNullOrWhiteSpace(payload.TriggerType) ? "Schedule" : payload.TriggerType.Trim(),
                    ScheduleIntervalMinutes = Math.Max(5, payload.ScheduleIntervalMinutes),
                    ScheduleCron = string.IsNullOrWhiteSpace(payload.ScheduleCron) ? null : payload.ScheduleCron.Trim(),
                    MaxRunsPerHour = Math.Clamp(payload.MaxRunsPerHour ?? PlatformAutomationRule.DefaultMaxRunsPerHour, 1, 1000),
                    TriggerEventType = payload.TriggerEventType?.Trim(),
                    ConditionsJson = string.IsNullOrWhiteSpace(payload.ConditionsJson) ? "{}" : payload.ConditionsJson,
                    ActionsJson = string.IsNullOrWhiteSpace(payload.ActionsJson) ? "[]" : payload.ActionsJson,
                    IsEnabled = payload.IsEnabled,
                    IsBuiltIn = false,
                    CreatedByEmail = CurrentEmail(),
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                lock (store.SyncRoot)
                {
                    store.AutomationRules.Add(rule);
                }
                return Ok(rule);
            }
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var forward = new
            {
                payload.Name,
                payload.Description,
                payload.TargetApp,
                payload.JobKey,
                payload.TriggerType,
                payload.ScheduleIntervalMinutes,
                payload.TriggerEventType,
                payload.ConditionsJson,
                payload.ActionsJson,
                payload.IsEnabled,
                payload.ScheduleCron,
                payload.MaxRunsPerHour,
                actorEmail = CurrentEmail(),
            };
            var json = await autoClient.CreateRuleJsonAsync(forward, ct);
            await RecordAuditAsync("AutomationRuleCreated", null, new { payload.Name, payload.TriggerType }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    [HttpPut("rules/{id:guid}")]
    public async Task<IActionResult> UpdateRule(Guid id, [FromBody] SaveAutomationRulePayload payload, CancellationToken ct)
    {
        // With an engine, it validates: only it knows the stored actions of a built-in rule
        if (!autoClient.IsConfigured && ValidateRulePayload(payload) is { } invalid) return BadRequest(new { error = invalid });
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is null)
            {
                var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
                lock (store.SyncRoot)
                {
                    var rule = store.AutomationRules.FirstOrDefault(r => r.Id == id);
                    if (rule is null) return NotFound(new { error = "Rule not found." });
                    rule.Name = payload.Name.Trim();
                    rule.Description = payload.Description?.Trim() ?? string.Empty;
                    rule.TargetApp = string.IsNullOrWhiteSpace(payload.TargetApp) ? rule.TargetApp : payload.TargetApp.Trim();
                    rule.JobKey = payload.JobKey?.Trim() ?? rule.JobKey;
                    rule.TriggerType = string.IsNullOrWhiteSpace(payload.TriggerType) ? rule.TriggerType : payload.TriggerType.Trim();
                    rule.ScheduleIntervalMinutes = Math.Max(5, payload.ScheduleIntervalMinutes);
                    rule.ScheduleCron = string.IsNullOrWhiteSpace(payload.ScheduleCron) ? null : payload.ScheduleCron.Trim();
                    rule.MaxRunsPerHour = Math.Clamp(payload.MaxRunsPerHour ?? rule.MaxRunsPerHour, 1, 1000);
                    rule.TriggerEventType = payload.TriggerEventType?.Trim();
                    rule.ConditionsJson = string.IsNullOrWhiteSpace(payload.ConditionsJson) ? "{}" : payload.ConditionsJson;
                    rule.ActionsJson = string.IsNullOrWhiteSpace(payload.ActionsJson) ? "[]" : payload.ActionsJson;
                    rule.IsEnabled = payload.IsEnabled;
                    rule.UpdatedAt = DateTimeOffset.UtcNow;
                    return Ok(rule);
                }
            }
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var forward = new
            {
                payload.Name,
                payload.Description,
                payload.TargetApp,
                payload.JobKey,
                payload.TriggerType,
                payload.ScheduleIntervalMinutes,
                payload.TriggerEventType,
                payload.ConditionsJson,
                payload.ActionsJson,
                payload.IsEnabled,
                payload.ScheduleCron,
                payload.MaxRunsPerHour,
                actorEmail = CurrentEmail(),
            };
            var json = await autoClient.UpdateRuleJsonAsync(id, forward, ct);
            await RecordAuditAsync("AutomationRuleUpdated", id, new { payload.Name, payload.IsEnabled }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    [HttpPost("rules/{id:guid}/toggle")]
    public async Task<IActionResult> ToggleRule(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is null)
            {
                var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
                lock (store.SyncRoot)
                {
                    var rule = store.AutomationRules.FirstOrDefault(r => r.Id == id);
                    if (rule is null) return NotFound(new { error = "Rule not found." });
                    rule.IsEnabled = !rule.IsEnabled;
                    rule.UpdatedAt = DateTimeOffset.UtcNow;
                    return Ok(rule);
                }
            }
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.ToggleRuleJsonAsync(id, ct);
            await RecordAuditAsync("AutomationRuleToggled", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    [HttpDelete("rules/{id:guid}")]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is null)
            {
                var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
                lock (store.SyncRoot)
                {
                    var removed = store.AutomationRules.RemoveAll(r => r.Id == id && !r.IsBuiltIn) > 0;
                    return removed ? Ok(new { removed = true, id }) : BadRequest(new { error = "Rule not found or built-in." });
                }
            }
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.DeleteRuleJsonAsync(id, ct);
            await RecordAuditAsync("AutomationRuleDeleted", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    /// <summary>Run now. Issue #292: an event rule can run for one record (a case number or a record ID), and dryRun only shows what it would do.</summary>
    [HttpPost("rules/{id:guid}/run")]
    public async Task<IActionResult> RunRule(Guid id, [FromQuery] string? record, [FromQuery] bool? dryRun, CancellationToken ct)
    {
        if (record is { Length: > 100 }) return BadRequest(new { error = "The record number or ID is too long." });
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is null)
            {
                var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
                lock (store.SyncRoot)
                {
                    var rule = store.AutomationRules.FirstOrDefault(r => r.Id == id);
                    if (rule is null) return NotFound(new { error = "Rule not found." });
                    var now = DateTimeOffset.UtcNow;
                    rule.LastRunAt = now;
                    rule.LastRunStatus = "Succeeded";
                    store.JobRuns.Insert(0, new PlatformAutomationJobRun
                    {
                        Id = Guid.NewGuid(),
                        JobName = rule.JobKey ?? rule.Name,
                        TargetApp = rule.TargetApp,
                        TriggerSource = "Manual",
                        Status = "Succeeded",
                        StartedAt = now,
                        FinishedAt = now.AddSeconds(1),
                        SummaryJson = "{\"demo\":true}",
                    });
                    return Ok(new { triggered = true, ruleId = id });
                }
            }
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.RunRuleJsonAsync(id, ct, record, dryRun == true);
            if (dryRun != true) await RecordAuditAsync("AutomationRuleTriggered", id, new { ruleId = id, record = record?.Trim() }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    [HttpPost("rules/test-run")]
    [LiveDataOnly] // it lists the matching customers and records
    public async Task<IActionResult> TestRun([FromBody] SaveAutomationRulePayload payload, [FromQuery] Guid? ruleId, [FromQuery] string? record, CancellationToken ct)
    {
        if (record is { Length: > 100 }) return BadRequest(new { error = "The record number or ID is too long." });
        if (!autoClient.IsConfigured)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "A test run needs the automation engine." });
        }

        try
        {
            var json = await autoClient.TestRunJsonAsync(ruleId, new
            {
                payload.Name,
                payload.ConditionsJson,
                payload.ActionsJson,
                payload.ScheduleCron,
                payload.ScheduleIntervalMinutes,
                payload.IsEnabled,
                payload.TriggerType,
                payload.TriggerEventType,
            }, ct, record);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    /// <summary>A new secret for the rule's inbound endpoint. The old one stops working; this one is shown once.</summary>
    [HttpPost("rules/{id:guid}/inbound-secret")]
    public async Task<IActionResult> NewInboundSecret(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "An inbound endpoint needs the automation engine." });
        }

        try
        {
            var json = await autoClient.NewInboundSecretJsonAsync(id, ct);
            await RecordAuditAsync("AutomationInboundSecretCreated", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    [HttpGet("rules/{id:guid}/runs")]
    public async Task<IActionResult> GetRuleRuns(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is not null)
            {
                return Ok(await db.AutomationJobRuns.AsNoTracking()
                    .Where(r => r.RuleId == id).OrderByDescending(r => r.StartedAt).Take(30).ToListAsync(ct));
            }

            var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
            lock (store.SyncRoot)
            {
                var rule = store.AutomationRules.FirstOrDefault(r => r.Id == id);
                if (rule is null) return NotFound(new { error = "Rule not found." });
                return Ok(store.JobRuns.Where(r => r.RuleId == id || r.JobName == rule.JobKey)
                    .OrderByDescending(r => r.StartedAt).Take(30).ToList());
            }
        }

        try
        {
            return Content(await autoClient.GetRuleRunsJsonAsync(id, ct) ?? "[]", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    [HttpPost("jobs/trigger/{jobName}")]
    public async Task<IActionResult> TriggerJob(string jobName, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<SamSyncDbContext>();
            if (db is null)
            {
                var store = serviceProvider.GetRequiredService<AdminInMemoryStore>();
                var now = DateTimeOffset.UtcNow;
                lock (store.SyncRoot)
                {
                    store.JobRuns.Insert(0, new PlatformAutomationJobRun
                    {
                        Id = Guid.NewGuid(),
                        JobName = jobName,
                        TargetApp = jobName.StartsWith("orbit.", StringComparison.OrdinalIgnoreCase) ? "orbit" : "samsync",
                        TriggerSource = "Manual",
                        Status = "Succeeded",
                        StartedAt = now,
                        FinishedAt = now.AddSeconds(1),
                        SummaryJson = "{\"demo\":true}",
                    });
                }
                return Ok(new { triggered = true, jobName });
            }
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.TriggerJobJsonAsync(jobName, ct);
            await RecordAuditAsync("AutomationJobTriggered", null, new { jobName }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return EngineFailed(ex);
        }
    }

    private async Task RecordAuditAsync(string action, Guid? entityId, object diff, CancellationToken ct)
    {
        var db = serviceProvider.GetService<SamSyncDbContext>();
        if (db is null) return;

        db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(),
            ActorUserId = CurrentAdminId(),
            SourceApp = "admin",
            Action = action,
            EntitySchema = "platform",
            EntityTable = "automation_rules",
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(diff, JsonOptions),
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct);
    }

    private static string? ValidateRulePayload(SaveAutomationRulePayload payload)
        => RuleValidation.Validate(payload.Name, payload.ConditionsJson, payload.ActionsJson, payload.ScheduleCron,
            isInbound: string.Equals(payload.TriggerType, InboundPayload.Trigger, StringComparison.OrdinalIgnoreCase),
            eventType: string.Equals(payload.TriggerType, AppEvents.Trigger, StringComparison.OrdinalIgnoreCase) ? payload.TriggerEventType?.Trim() ?? "" : null);

    private static object TryParseErrorBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new { error = "Automation engine request failed." };
        try { return JsonSerializer.Deserialize<JsonElement>(body, JsonOptions); }
        catch { return new { error = body }; }
    }
}
