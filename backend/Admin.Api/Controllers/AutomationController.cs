using System.Security.Claims;
using System.Text.Json;
using Admin.Api.Auth;
using Admin.Api.Data;
using Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace Admin.Api.Controllers;

[ApiController]
[Route("api/automation")]
[Authorize(Policy = AdminPolicies.AdminOnly)]
public sealed class AutomationController(
    AdminAutoEngineClient autoClient,
    IServiceProvider serviceProvider,
    IConfiguration configuration) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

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
        bool IsEnabled);

    private Guid? CurrentAdminId()
        => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private string CurrentEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    [HttpGet("overview")]
    public async Task<IActionResult> GetOverview(CancellationToken ct)
    {
        var rawVisualUrl = configuration["VISUAL_WORKFLOW_URL"];
        var visualWorkflowUrl = string.IsNullOrWhiteSpace(rawVisualUrl) ? null : rawVisualUrl.Trim().TrimEnd('/');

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
                    visualWorkflowUrl,
                    rules = rulesDoc.RootElement.Clone(),
                    runs = runsEl,
                    watermarks = watermarksEl,
                });
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                engineError = ex.Message;
            }
        }

        var db = serviceProvider.GetService<PlatformDbContext>();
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
                    visualWorkflowUrl,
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
            visualWorkflowUrl,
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
            var db = serviceProvider.GetService<PlatformDbContext>();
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
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPut("rules/{id:guid}")]
    public async Task<IActionResult> UpdateRule(Guid id, [FromBody] SaveAutomationRulePayload payload, CancellationToken ct)
    {
        if (ValidateRulePayload(payload) is { } invalid) return BadRequest(new { error = invalid });
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<PlatformDbContext>();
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
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("rules/{id:guid}/toggle")]
    public async Task<IActionResult> ToggleRule(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<PlatformDbContext>();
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
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpDelete("rules/{id:guid}")]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<PlatformDbContext>();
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
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("rules/{id:guid}/run")]
    public async Task<IActionResult> RunRule(Guid id, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<PlatformDbContext>();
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
            var json = await autoClient.RunRuleJsonAsync(id, ct);
            await RecordAuditAsync("AutomationRuleTriggered", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AdminAutoEngineHttpException ex)
        {
            return StatusCode(ex.StatusCode, TryParseErrorBody(ex.ResponseBody));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("jobs/trigger/{jobName}")]
    public async Task<IActionResult> TriggerJob(string jobName, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
            var db = serviceProvider.GetService<PlatformDbContext>();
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
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    private async Task RecordAuditAsync(string action, Guid? entityId, object diff, CancellationToken ct)
    {
        var db = serviceProvider.GetService<PlatformDbContext>();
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

    // KEEP IN STEP: SamSync.Automation/Program.cs ValidateRuleRequest, so demo mode answers like the engine.
    private static string? ValidateRulePayload(SaveAutomationRulePayload payload)
    {
        if (string.IsNullOrWhiteSpace(payload.Name) || payload.Name.Trim().Length > 120)
            return "Rule name is required and must be 120 characters or fewer.";
        if (!IsJsonOfKind(payload.ConditionsJson, JsonValueKind.Object))
            return "ConditionsJson must be a valid JSON object.";
        if (!IsJsonOfKind(payload.ActionsJson, JsonValueKind.Array))
            return "ActionsJson must be a valid JSON array.";
        return null;
    }

    private static bool IsJsonOfKind(string? raw, JsonValueKind kind)
    {
        if (string.IsNullOrWhiteSpace(raw)) return true;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == kind;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static object TryParseErrorBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new { error = "Automation engine request failed." };
        try { return JsonSerializer.Deserialize<JsonElement>(body, JsonOptions); }
        catch { return new { error = body }; }
    }
}
