using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SamSync.Api.Auth;
using SamSync.Api.Services;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Api.Controllers;

[ApiController]
[Route("api/automation")]
[Authorize(Policy = AuthorizationPolicies.AutomationManage)]
public sealed class AutomationController(
    AutoEngineClient autoClient,
    IServiceProvider serviceProvider,
    IConfiguration configuration) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private Guid? TryGetCurrentUserId()
    {
        if (User.HasClaim(ApiClientAuthService.AuthTypeClaim, ApiClientAuthService.AuthTypeApiClient))
        {
            return null;
        }
        return Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsed)
            ? parsed
            : null;
    }

    private string CurrentEmail()
        => User.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    [HttpGet("overview")]
    public async Task<IActionResult> GetOverview(CancellationToken ct)
    {
        var rawVisualUrl = configuration["VISUAL_WORKFLOW_URL"];
        var visualWorkflowUrl = string.IsNullOrWhiteSpace(rawVisualUrl) ? null : rawVisualUrl.Trim();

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
                    watermarks = watermarksEl
                });
            }
            catch (Exception ex)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
            }
        }

        var db = serviceProvider.GetService<PlatformDbContext>();
        if (db is null)
        {
            return Ok(new
            {
                engineConfigured = false,
                visualWorkflowUrl,
                rules = Array.Empty<object>(),
                runs = Array.Empty<object>(),
                watermarks = Array.Empty<object>()
            });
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
            engineConfigured = false,
            visualWorkflowUrl,
            rules,
            runs,
            watermarks
        });
    }

    [HttpPost("rules")]
    public async Task<IActionResult> CreateRule([FromBody] SaveAutomationRulePayload payload, CancellationToken ct)
    {
        if (!autoClient.IsConfigured)
        {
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
                actorEmail = CurrentEmail()
            };
            var json = await autoClient.CreateRuleJsonAsync(forward, ct);
            await RecordAuditAsync("AutomationRuleCreated", null, new { payload.Name, payload.TriggerType }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AutoEngineHttpException ex)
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
        if (!autoClient.IsConfigured)
        {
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
                actorEmail = CurrentEmail()
            };
            var json = await autoClient.UpdateRuleJsonAsync(id, forward, ct);
            await RecordAuditAsync("AutomationRuleUpdated", id, new { payload.Name, payload.IsEnabled }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AutoEngineHttpException ex)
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
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.ToggleRuleJsonAsync(id, ct);
            await RecordAuditAsync("AutomationRuleToggled", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AutoEngineHttpException ex)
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
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.DeleteRuleJsonAsync(id, ct);
            await RecordAuditAsync("AutomationRuleDeleted", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AutoEngineHttpException ex)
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
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.RunRuleJsonAsync(id, ct);
            await RecordAuditAsync("AutomationRuleTriggered", id, new { ruleId = id }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AutoEngineHttpException ex)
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
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "AUTO_ENGINE_URL is not configured." });
        }

        try
        {
            var json = await autoClient.TriggerJobJsonAsync(jobName, ct);
            await RecordAuditAsync("AutomationJobTriggered", null, new { jobName }, ct);
            return Content(json ?? "{}", "application/json");
        }
        catch (AutoEngineHttpException ex)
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
            ActorUserId = TryGetCurrentUserId(),
            SourceApp = "samsync",
            Action = action,
            EntitySchema = "platform",
            EntityTable = "automation_rules",
            EntityId = entityId,
            DiffJson = JsonSerializer.Serialize(diff, JsonOptions),
            OccurredAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }

    private static object TryParseErrorBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new { error = "Automation engine request failed." };
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(body, JsonOptions);
        }
        catch
        {
            return new { error = body };
        }
    }
}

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
