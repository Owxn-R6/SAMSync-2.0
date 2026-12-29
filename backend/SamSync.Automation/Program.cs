using Microsoft.Extensions.Http.Resilience;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SamSync.Automation;
using SamSyncOrbit.Connectors;
using SamSyncOrbit.Connectors.Abstractions;
using SamSyncOrbit.Connectors.Secrets;
using SamSyncOrbit.Auth;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;
using SamSyncOrbit.SnowAtlasHealth;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

builder.Services.AddHttpClient("notify-wake", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
}).AddStandardResilienceHandler(o => o.Retry.DisableForUnsafeHttpMethods());

builder.Services.AddConnectorPlatform(builder.Configuration);
builder.Services.AddSnowAtlasHealth(builder.Configuration);
builder.Services.AddSingleton<ConnectorUpsertPipeline>();
builder.Services.AddSingleton<ConnectorSyncWorker>();
builder.Services.AddSingleton<ICaseJournalReader, ServiceNowCaseJournalReader>();

var pgConnection = builder.Configuration.GetConnectionString("Default");
var dbConfigured = !string.IsNullOrWhiteSpace(pgConnection);
// Issue #27: scheduled jobs run on one replica at a time
builder.Services.AddSingleton<IJobLock>(dbConfigured ? new PostgresJobLock(pgConnection!) : new LocalJobLock());

if (dbConfigured)
{
    builder.Services.AddSamSyncPostgres(pgConnection!);
    builder.Services.AddDbContext<InboundDbContext>(o => o.UseSharedPostgres(pgConnection!));
    builder.Services.AddSingleton<InboundRuleLimiter>();
    builder.Services.AddScoped<IMessageBus, PostgresOutboxMessageBus>();
    builder.Services.AddSingleton<ScheduledAutomationWorker>();
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ScheduledAutomationWorker>());
    // Issue #141: AI case summaries. Does nothing until Azure OpenAI is added in the Admin console.
    builder.Services.AddHttpClient("azure-openai", c => c.Timeout = TimeSpan.FromSeconds(90));
    builder.Services.AddSingleton<ICaseSummarizer, AzureOpenAiCaseSummarizer>();
    builder.Services.AddSingleton<ICaseNotesReader, ServiceNowCaseNotesReader>();
    builder.Services.AddHostedService<CaseSummaryWorker>();
    // Issue #682: meaning-based problem matching, through the shared AI wrapper. Off until an Admin turns it on.
    builder.Services.AddSingleton<IEmbeddingModel, AzureOpenAiEmbeddingModel>();
    builder.Services.AddSingleton<AiService>();
    builder.Services.AddSingleton<ProblemMatching>();
    // Issue #561: made-up readings for the demo customers. Used by nothing else here, so real data never reaches the demo database
    var demoConnection = builder.Configuration.GetConnectionString("Demo");
    if (!string.IsNullOrWhiteSpace(demoConnection))
        builder.Services.AddSingleton(sp => new DemoFeed(
            () => new SamSyncDbContext(new DbContextOptionsBuilder<SamSyncDbContext>().UseSharedPostgres(demoConnection).Options),
            pgConnection!, sp.GetRequiredService<ConnectorUpsertPipeline>(), sp.GetRequiredService<SamSyncOrbit.Connectors.Security.OutboundUrlValidator>(),
            sp.GetRequiredService<IJobLock>(), sp.GetRequiredService<ILogger<DemoFeed>>()));
}
else
{
    builder.Services.TryAddScoped<IMessageBus, PostgresOutboxMessageBus>();
    builder.Services.ForwardPlatformDbContext(); // tests give this app a context without a connection string
}

var app = builder.Build();

// Issue #29: an unhandled error answers with RFC 7807 ProblemDetails, never the exception text
app.UseExceptionHandler();
// Issue #38: the Container Apps probes answer before anything that could need the database or a sign-in
app.UseHealthProbes();

// Issue #666: the Flexera case job's routes take its own key instead (FlexeraJobEndpoints)
app.UseWhen(c => !c.Request.Path.StartsWithSegments(FlexeraJobEndpoints.Prefix), b => b.UseInternalKey(builder.Configuration));
app.MapFlexeraJob();

app.MapGet("/health", async (IServiceProvider sp, CancellationToken ct) =>
{
    var dbConnected = false;
    var ruleCount = 0;
    var enabledRuleCount = 0;

    if (dbConfigured)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        dbConnected = await db.Database.CanConnectAsync(ct);
        if (dbConnected)
        {
            var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
            await worker.EnsureBootstrappedAsync(ct);
            ruleCount = await db.AutomationRules.CountAsync(ct);
            enabledRuleCount = await db.AutomationRules.CountAsync(r => r.IsEnabled, ct);
        }
    }

    return Results.Ok(new
    {
        status = "healthy",
        service = "SamSync.Automation",
        version = "2.1.0",
        dbConfigured,
        dbConnected,
        ruleCount,
        enabledRuleCount
    });
});

app.MapGet("/api/jobs/runs", async (IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.Ok(new
        {
            runs = Array.Empty<object>(),
            watermarks = Array.Empty<object>(),
            summary = new { total = 0, succeeded = 0, failed = 0, running = 0 }
        });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var runs = await db.AutomationJobRuns.AsNoTracking()
        .OrderByDescending(r => r.StartedAt)
        .Take(40)
        .ToListAsync(ct);
    var watermarks = await db.SyncWatermarks.AsNoTracking()
        .OrderBy(w => w.IntegrationName)
        .ToListAsync(ct);

    var summary = new
    {
        total = runs.Count,
        succeeded = runs.Count(r => r.Status == "Succeeded"),
        failed = runs.Count(r => r.Status == "Failed"),
        running = runs.Count(r => r.Status == "Running")
    };

    return Results.Ok(new { runs, watermarks, summary });
});

app.MapPost("/api/jobs/trigger/{jobName}", async (string jobName, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    var run = await worker.RunJobAsync(jobName, "Manual", ct);
    return Results.Ok(run);
});

app.MapGet("/api/rules", async (IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.Ok(Array.Empty<object>());
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    await worker.EnsureBootstrappedAsync(ct);

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var rules = await db.AutomationRules.AsNoTracking()
        .OrderByDescending(r => r.IsBuiltIn)
        .ThenBy(r => r.Name)
        .ToListAsync(ct);
    return Results.Ok(rules);
});

app.MapPost("/api/rules", async (SaveAutomationRuleRequest req, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var validationError = ValidateRuleRequest(req);
    if (validationError is not null)
    {
        return Results.BadRequest(new { error = validationError });
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    await worker.EnsureBootstrappedAsync(ct);

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var now = DateTimeOffset.UtcNow;

    var entity = new PlatformAutomationRule
    {
        Id = Guid.NewGuid(),
        Name = req.Name.Trim(),
        Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
        TargetApp = NormalizeTargetApp(req.TargetApp),
        JobKey = string.IsNullOrWhiteSpace(req.JobKey) ? "custom.rule" : req.JobKey.Trim(),
        TriggerType = NormalizeTriggerType(req.TriggerType),
        ScheduleIntervalMinutes = Math.Clamp(req.ScheduleIntervalMinutes, 1, 43_200),
        ScheduleCron = NormalizeCron(req.ScheduleCron),
        MaxRunsPerHour = NormalizeMaxRuns(req.MaxRunsPerHour, PlatformAutomationRule.DefaultMaxRunsPerHour),
        TriggerEventType = string.IsNullOrWhiteSpace(req.TriggerEventType) ? null : req.TriggerEventType.Trim(),
        ConditionsJson = NormalizeJsonObject(req.ConditionsJson),
        ActionsJson = NormalizeJsonArray(req.ActionsJson),
        IsEnabled = req.IsEnabled,
        IsBuiltIn = false,
        CreatedByEmail = string.IsNullOrWhiteSpace(req.ActorEmail) ? "admin@samsync" : req.ActorEmail.Trim(),
        CreatedAt = now,
        UpdatedAt = now
    };

    db.AutomationRules.Add(entity);
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/rules/{entity.Id}", entity);
});

app.MapPut("/api/rules/{id:guid}", async (Guid id, SaveAutomationRuleRequest req, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    await worker.EnsureBootstrappedAsync(ct);

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var entity = await db.AutomationRules.FirstOrDefaultAsync(r => r.Id == id, ct);
    if (entity is null)
    {
        return Results.NotFound(new { error = "Automation rule not found." });
    }

    var validationError = ValidateRuleRequest(req, entity);
    if (validationError is not null)
    {
        return Results.BadRequest(new { error = validationError });
    }

    entity.Name = req.Name.Trim();
    entity.Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
    entity.TargetApp = NormalizeTargetApp(req.TargetApp);
    entity.TriggerType = NormalizeTriggerType(req.TriggerType);
    entity.ScheduleIntervalMinutes = Math.Clamp(req.ScheduleIntervalMinutes, 1, 43_200);
    entity.ScheduleCron = NormalizeCron(req.ScheduleCron);
    entity.MaxRunsPerHour = NormalizeMaxRuns(req.MaxRunsPerHour, entity.MaxRunsPerHour);
    entity.TriggerEventType = string.IsNullOrWhiteSpace(req.TriggerEventType) ? null : req.TriggerEventType.Trim();
    entity.ConditionsJson = NormalizeJsonObject(req.ConditionsJson);
    if (!entity.IsBuiltIn)
    {
        entity.ActionsJson = NormalizeJsonArray(req.ActionsJson);
    }
    entity.IsEnabled = req.IsEnabled;
    entity.UpdatedAt = DateTimeOffset.UtcNow;

    await db.SaveChangesAsync(ct);
    return Results.Ok(entity);
});

app.MapPost("/api/rules/{id:guid}/toggle", async (Guid id, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    await worker.EnsureBootstrappedAsync(ct);

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var entity = await db.AutomationRules.FirstOrDefaultAsync(r => r.Id == id, ct);
    if (entity is null)
    {
        return Results.NotFound(new { error = "Automation rule not found." });
    }

    entity.IsEnabled = !entity.IsEnabled;
    entity.UpdatedAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync(ct);
    return Results.Ok(entity);
});

app.MapDelete("/api/rules/{id:guid}", async (Guid id, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var entity = await db.AutomationRules.FirstOrDefaultAsync(r => r.Id == id, ct);
    if (entity is null)
    {
        return Results.NotFound(new { error = "Automation rule not found." });
    }
    if (entity.IsBuiltIn)
    {
        return Results.BadRequest(new { error = "Built-in platform rules cannot be deleted (disable them instead)." });
    }

    db.AutomationRules.Remove(entity);
    await db.SaveChangesAsync(ct);
    return Results.Ok(new { deleted = true, id });
});

// Issue #292: run now. An event rule can run for one record (a case by its number, else the record's id); dryRun shows what it would do.
app.MapPost("/api/rules/{id:guid}/run", async (Guid id, string? record, bool? dryRun, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    RuleRecord? target = null;
    using (var lookup = sp.CreateScope())
    {
        var db = lookup.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var saved = await db.AutomationRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        if (saved is null) return Results.NotFound(new { error = "Automation rule not found." });
        if (!string.IsNullOrWhiteSpace(record))
        {
            if (saved.TriggerType != AppEvents.Trigger || saved.TriggerEventType is null)
                return Results.BadRequest(new { error = "Only a rule started by an app event can run for one record." });
            target = await AppEventRecords.ForRecordAsync(db, saved.TriggerEventType, record, ct);
            if (target is null) return Results.NotFound(new { error = "No record with that number or ID was found." });
        }
        if (dryRun == true) return Results.Ok(new { steps = await RulePreview.RunAsync(db, saved, ct, record: target) });
        // A manual run still respects the rule's conditions for the record it was given
        if (target is not null && (await RulePreview.RunAsync(db, saved, ct, record: target)).Any(s => s.Action == "conditions"))
            return Results.BadRequest(new { error = "This record does not match the rule's conditions, so nothing was run." });
    }

    var worker = sp.GetRequiredService<ScheduledAutomationWorker>();
    try
    {
        var run = await worker.RunRuleAsync(id, "Manual", ct, target);
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        var rule = await db.AutomationRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
        return Results.Ok(new { rule, run });
    }
    catch (KeyNotFoundException ex)
    {
        return Results.NotFound(new { error = ex.Message });
    }
});

// Issue #292: what a rule (saved or not) would do right now. Changes nothing.
app.MapPost("/api/rules/test-run", async (SaveAutomationRuleRequest req, Guid? ruleId, string? record, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.BadRequest(new { error = "Database connection is not configured." });
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    PlatformAutomationRule? saved = null;
    if (ruleId is not null)
    {
        saved = await db.AutomationRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (saved is null) return Results.NotFound(new { error = "Automation rule not found." });
    }

    var validationError = ValidateRuleRequest(req, saved);
    if (validationError is not null)
    {
        return Results.BadRequest(new { error = validationError });
    }

    var draft = new PlatformAutomationRule
    {
        Name = req.Name.Trim(),
        JobKey = saved?.JobKey ?? "custom.rule",
        IsBuiltIn = saved?.IsBuiltIn ?? false,
        TriggerType = NormalizeTriggerType(req.TriggerType),
        TriggerEventType = string.IsNullOrWhiteSpace(req.TriggerEventType) ? null : req.TriggerEventType.Trim(),
        ConditionsJson = NormalizeJsonObject(req.ConditionsJson),
        ActionsJson = saved is { IsBuiltIn: true } ? saved.ActionsJson : NormalizeJsonArray(req.ActionsJson)
    };
    RuleRecord? target = null;
    if (!string.IsNullOrWhiteSpace(record) && draft is { TriggerType: AppEvents.Trigger, TriggerEventType: { } eventType })
    {
        target = await AppEventRecords.ForRecordAsync(db, eventType, record, ct);
        if (target is null) return Results.NotFound(new { error = "No record with that number or ID was found." });
    }
    return Results.Ok(new { steps = await RulePreview.RunAsync(db, draft, ct, record: target) });
});

// Issue #292: "When an API call comes in". The Admin API is the public face; it checks size and type, and audits.
app.MapPost("/api/rules/{id:guid}/inbound-secret", async (Guid id, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured) return Results.BadRequest(new { error = "Database connection is not configured." });

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    if (!await db.AutomationRules.AnyAsync(r => r.Id == id && r.TriggerType == InboundPayload.Trigger && !r.IsBuiltIn, ct))
        return Results.NotFound(new { error = "Save the rule with the API call trigger first." });

    return Results.Ok(new { secret = await InboundTrigger.NewSecretAsync(scope.ServiceProvider.GetRequiredService<InboundDbContext>(), id, ct) });
});

app.MapPost("/api/rules/{id:guid}/inbound", async (Guid id, InboundCall call, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured) return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);

    using var scope = sp.CreateScope();
    var services = scope.ServiceProvider;
    var (status, error, notified) = await InboundTrigger.ReceiveAsync(
        services.GetRequiredService<SamSyncDbContext>(), services.GetRequiredService<InboundDbContext>(),
        services.GetRequiredService<IMessageBus>(), services.GetRequiredService<InboundRuleLimiter>(), id, call, ct, services);
    if (notified) services.GetRequiredService<ScheduledAutomationWorker>().WakeNotifyEngineFireAndForget();

    return error is null ? Results.Json(new { accepted = true }, statusCode: status) : Results.Json(new { error }, statusCode: status);
});

app.MapGet("/api/rules/{id:guid}/runs", async (Guid id, IServiceProvider sp, CancellationToken ct) =>
{
    if (!dbConfigured)
    {
        return Results.Ok(Array.Empty<object>());
    }

    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
    var rule = await db.AutomationRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
    if (rule is null) return Results.NotFound(new { error = "Automation rule not found." });

    // Runs from before db/053 have no rule id, only the name they were logged under
    var jobName = rule.IsBuiltIn ? rule.JobKey : $"rule:{rule.Name}";
    return Results.Ok(await db.AutomationJobRuns.AsNoTracking()
        .Where(r => r.RuleId == id || (r.RuleId == null && r.JobName == jobName))
        .OrderByDescending(r => r.StartedAt)
        .Take(30)
        .ToListAsync(ct));
});

// =============================================================================
// Connector Control Plane Endpoints (protected by X-Internal-Key middleware)
// =============================================================================

app.MapPost("/api/connectors/{id:guid}/test", async (
    Guid id,
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var body = await TryReadOptionalJsonAsync<ConnectorTriggerRequest>(httpRequest, ct);
    var result = await connectorWorker.TestConnectionAsync(id, "Saved", body?.TriggeredBy, ct);
    return result is null
        ? Results.NotFound(new { error = "Platform connection not found." })
        : Results.Ok(result);
});

app.MapPost("/api/connectors/test-draft", async (
    HttpRequest httpRequest,
    IConnectorAdapterRegistry adapterRegistry,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    TestDraftConnectorBody? req;
    try
    {
        req = await TryReadOptionalJsonAsync<TestDraftConnectorBody>(httpRequest, ct);
    }
    catch (JsonException)
    {
        return Results.BadRequest(new { error = "Request body must be valid JSON." });
    }

    if (req is null || string.IsNullOrWhiteSpace(req.PlatformType) || string.IsNullOrWhiteSpace(req.BaseUrl))
    {
        return Results.BadRequest(new { error = "platformType and baseUrl are required." });
    }

    if (adapterRegistry.Resolve(req.PlatformType) is null)
    {
        return Results.BadRequest(new { error = $"Unsupported platformType '{req.PlatformType}'." });
    }

    var result = await connectorWorker.TestDraftAsync(new TestDraftConnectorRequest(
        ConnectionId: req.ConnectionId,
        PlatformType: req.PlatformType,
        BaseUrl: req.BaseUrl,
        AuthMode: req.AuthMode,
        TenantOrSiteKey: req.TenantOrSiteKey,
        MetadataJson: req.MetadataJson,
        TriggeredBy: req.TriggeredBy,
        Credentials: req.Credentials), ct);

    return Results.Ok(result);
});

app.MapPost("/api/connectors/{id:guid}/oauth/exchange", async (
    Guid id,
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    OAuthExchangeBody? body;
    try
    {
        body = await TryReadOptionalJsonAsync<OAuthExchangeBody>(httpRequest, ct);
    }
    catch (JsonException)
    {
        return Results.BadRequest(new { error = "Request body must be valid JSON." });
    }

    if (body is null || string.IsNullOrWhiteSpace(body.Code) || string.IsNullOrWhiteSpace(body.RedirectUri))
    {
        return Results.BadRequest(new { error = "code and redirectUri are required." });
    }

    var result = await connectorWorker.ExchangeOAuthCodeAsync(id, body.Code, body.RedirectUri, body.ActorUserId, ct);
    return result is null
        ? Results.NotFound(new { error = "Platform connection not found." })
        : Results.Ok(result);
});

app.MapPost("/api/connectors/test-all", async (
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var body = await TryReadOptionalJsonAsync<TestAllConnectorsRequest>(httpRequest, ct);
    var result = await connectorWorker.TestAllAsync(
        triggeredBy: body?.TriggeredBy,
        includeDisabled: body?.IncludeDisabled ?? false,
        platformType: body?.PlatformType,
        ct: ct);
    return Results.Ok(result);
});

app.MapPost("/api/connectors/{id:guid}/poll", async (
    Guid id,
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var body = await TryReadOptionalJsonAsync<ConnectorTriggerRequest>(httpRequest, ct);
    var result = await connectorWorker.PollConnectionAsync(id, body?.TriggeredBy, ct);
    return result is null
        ? Results.NotFound(new { error = "Platform connection not found." })
        : Results.Ok(result);
});

app.MapPost("/api/connectors/datasets/{datasetId:guid}/poll", async (
    Guid datasetId,
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var body = await TryReadOptionalJsonAsync<ConnectorTriggerRequest>(httpRequest, ct);
    var result = await connectorWorker.PollDatasetAsync(datasetId, body?.TriggeredBy, ct);
    return result is null
        ? Results.NotFound(new { error = "Connection dataset not found." })
        : Results.Ok(result);
});

app.MapPost("/api/connectors/poll-due", async (
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var body = await TryReadOptionalJsonAsync<ConnectorTriggerRequest>(httpRequest, ct);
    // Not the request's token: the poller's curl gives up after 120 seconds, and a read cancelled then would save nothing,
    // so a slow dataset would be read again, first, every run and starve the rest.
    var result = await connectorWorker.PollDueAsync(body?.TriggeredBy, app.Lifetime.ApplicationStopping);
    if (sp.GetService<DemoFeed>() is { } demoFeed)
    {
        try { await demoFeed.RunDueAsync(DateTimeOffset.UtcNow, app.Lifetime.ApplicationStopping); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The live poll already finished; the demo customers just keep yesterday's reading
            app.Logger.LogError("The demo feed didn't run: {Kind}: {Reason}", ex.GetType().Name, ex.GetBaseException().Message);   // the database's own reason, not EF's "see the inner exception"
        }
    }
    return Results.Ok(result);
});

// Records read by a push-only job (the Flexera case and release notes jobs, which use a headless browser).
app.MapPost("/api/connectors/ingest", async (
    PushedRecordsRequest? body,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    if (body is null)
    {
        return Results.BadRequest(new { error = "A JSON body is required." });
    }

    var res = await connectorWorker.IngestPushedAsync(body, ct);
    return res.StatusCode == StatusCodes.Status200OK
        ? Results.Ok(res.Result)
        : Results.Json(new { error = res.Error }, statusCode: res.StatusCode);
});

app.MapPost("/api/connectors/outbound/process", async (
    HttpRequest httpRequest,
    IServiceProvider sp,
    ConnectorSyncWorker connectorWorker,
    CancellationToken ct) =>
{
    if (!HasPlatformDb(sp))
    {
        return Results.Json(new { error = "Database connection is not configured." }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    var body = await TryReadOptionalJsonAsync<ProcessOutboundRequest>(httpRequest, ct);
    var result = await connectorWorker.ProcessOutboundAsync(body?.BatchSize ?? 25, ct);
    return Results.Ok(result);
});

app.Run();

static bool HasPlatformDb(IServiceProvider sp)
{
    using var scope = sp.CreateScope();
    return scope.ServiceProvider.GetService<SamSyncDbContext>() is not null;
}

static async Task<T?> TryReadOptionalJsonAsync<T>(HttpRequest request, CancellationToken ct) where T : class
{
    if (request.ContentLength is 0)
    {
        return null;
    }

    request.EnableBuffering();
    using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
    var raw = await reader.ReadToEndAsync(ct);
    if (string.IsNullOrWhiteSpace(raw))
    {
        return null;
    }

    return JsonSerializer.Deserialize<T>(raw, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

static string? ValidateRuleRequest(SaveAutomationRuleRequest req, PlatformAutomationRule? saved = null)
    => RuleValidation.Validate(
        req.Name,
        req.ConditionsJson,
        saved is { IsBuiltIn: true } ? saved.ActionsJson : req.ActionsJson,
        req.ScheduleCron,
        saved is { IsBuiltIn: true, JobKey: Escalations.JobKey },
        NormalizeTriggerType(req.TriggerType) == InboundPayload.Trigger && saved is not { IsBuiltIn: true },
        eventType: NormalizeTriggerType(req.TriggerType) == AppEvents.Trigger && saved is not { IsBuiltIn: true } ? req.TriggerEventType?.Trim() ?? "" : null);

static string? NormalizeCron(string? raw) => string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

// Issue #465: left out keeps what the rule had; db/082 allows 1 to 1000
static int NormalizeMaxRuns(int? raw, int current) => raw is { } value ? Math.Clamp(value, 1, 1000) : current;

static string NormalizeTargetApp(string? raw)
{
    var val = raw?.Trim().ToLowerInvariant();
    return val is "orbit" or "platform" ? val : "samsync";
}

static string NormalizeTriggerType(string? raw)
{
    return raw?.Trim().ToLowerInvariant() switch
    {
        "event" => "Event",
        "manual" => "Manual",
        "api" => InboundPayload.Trigger,
        _ => "Schedule"
    };
}

static string NormalizeJsonObject(string? raw) => string.IsNullOrWhiteSpace(raw) ? "{}" : raw.Trim();
static string NormalizeJsonArray(string? raw) => string.IsNullOrWhiteSpace(raw) ? "[]" : raw.Trim();

public sealed record SaveAutomationRuleRequest(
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
    string? ActorEmail,
    string? ScheduleCron = null,
    int? MaxRunsPerHour = null);

public sealed record ConnectorTriggerRequest(string? TriggeredBy = null);

public sealed record TestAllConnectorsRequest(
    string? TriggeredBy = null,
    bool IncludeDisabled = false,
    string? PlatformType = null);

public sealed record OAuthExchangeBody(string? Code, string? RedirectUri, Guid? ActorUserId);

public sealed record TestDraftConnectorBody(
    Guid? ConnectionId,
    string PlatformType,
    string BaseUrl,
    string? AuthMode,
    string? TenantOrSiteKey,
    string? MetadataJson,
    string? TriggeredBy,
    ConnectorCredentials? Credentials);

public sealed record ProcessOutboundRequest(int BatchSize = 25);

public partial class Program;
