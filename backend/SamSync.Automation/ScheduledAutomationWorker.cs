using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Automation;
using SamSyncOrbit.SharedData.Entities;
using SamSyncOrbit.SharedData.Messaging;

namespace SamSync.Automation;

public sealed partial class ScheduledAutomationWorker(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<ScheduledAutomationWorker> logger,
    IJobLock jobLock,
    ProblemMatching? matching = null) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    // Every rule run holds this, on whichever replica: rules share handlers, so two must not overlap
    private const string RunLock = "automation:rules";
    private readonly string? _notifyEngineUrl = configuration["NOTIFY_ENGINE_URL"]?.Trim().TrimEnd('/');
    private readonly string? _internalKey = configuration["INTERNAL_SERVICE_KEY"]?.Trim();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);

        var nextSchedule = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow >= nextSchedule)
                {
                    nextSchedule = DateTimeOffset.UtcNow.AddSeconds(60);
                    await RunDueScheduledRulesAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error in scheduled automation loop.");
            }

            try
            {
                await DispatchAppEventsAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Error dispatching app events to event rules.");
            }

            try
            {
                // Events are looked at more often than schedules, so an event rule acts within seconds
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    // Set once the schema and built-in rules are in place: the DDL and GRANTs are not repeated on every run and request
    private volatile bool _bootstrapped;

    public async Task EnsureBootstrappedAsync(CancellationToken ct)
    {
        if (_bootstrapped) return;
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await AutomationBootstrap.EnsureSchemaAndSeedAsync(db, logger, ct, jobLock);
        _bootstrapped = true;
    }

    public async Task RunDueScheduledRulesAsync(CancellationToken ct)
    {
        // Another replica is already running rules: skip, and look again in a minute
        await using var turn = await jobLock.AcquireAsync(RunLock, wait: false, ct);
        if (turn is null) return;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await EnsureBootstrappedAsync(ct);

        var now = DateTimeOffset.UtcNow;
        var scheduledRules = await db.AutomationRules.AsNoTracking()
            .Where(r => r.IsEnabled && r.TriggerType == "Schedule")
            .OrderByDescending(r => r.IsBuiltIn)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        foreach (var rule in scheduledRules)
        {
            var intervalMinutes = Math.Max(1, rule.ScheduleIntervalMinutes);
            // Cron counts from the last run or edit (both set UpdatedAt), so saving a rule never fires a past slot
            var isDue = !string.IsNullOrWhiteSpace(rule.ScheduleCron)
                ? CronSchedule.TryParse(rule.ScheduleCron)?.IsDue(rule.UpdatedAt, now) == true
                : !rule.LastRunAt.HasValue || (now - rule.LastRunAt.Value).TotalMinutes >= intervalMinutes;
            if (isDue)
            {
                await RunRuleLockedAsync(rule.Id, "Schedule", ct);
            }
        }
    }

    public async Task<PlatformAutomationJobRun> RunJobAsync(string jobName, string triggerSource, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        await EnsureBootstrappedAsync(ct);

        var matchingRule = await db.AutomationRules.AsNoTracking()
            .FirstOrDefaultAsync(r => r.JobKey == jobName, ct);

        if (matchingRule is not null)
        {
            return await RunRuleAsync(matchingRule.Id, triggerSource, ct);
        }

        await using var turn = await jobLock.AcquireAsync(RunLock, wait: true, ct);
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var targetApp = jobName.StartsWith("orbit.", StringComparison.OrdinalIgnoreCase) ? "orbit" : "samsync";
        var run = new PlatformAutomationJobRun
        {
            Id = Guid.NewGuid(),
            JobName = jobName,
            TargetApp = targetApp,
            TriggerSource = triggerSource,
            Status = "Running",
            StartedAt = DateTimeOffset.UtcNow
        };
        db.AutomationJobRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            var (summary, publishedNotification) = await ExecuteBuiltInHandlerAsync(
                jobName,
                run.Id,
                "{}",
                db,
                bus,
                ct);
            run.Status = "Succeeded";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.SummaryJson = JsonSerializer.Serialize(summary, JsonOptions);
            await db.SaveChangesAsync(ct);

            if (publishedNotification)
            {
                WakeNotifyEngineFireAndForget();
            }

            return run;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            run.Status = "Failed";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.SummaryJson = JsonSerializer.Serialize(new { error = ex.Message }, JsonOptions);
            await db.SaveChangesAsync(ct);
            return run;
        }
    }

    public async Task<PlatformAutomationJobRun> RunRuleAsync(Guid ruleId, string triggerSource, CancellationToken ct, RuleRecord? record = null)
    {
        await using var turn = await jobLock.AcquireAsync(RunLock, wait: true, ct);
        return await RunRuleLockedAsync(ruleId, triggerSource, ct, record);
    }

    /// <param name="depth">How many rule runs led here (issue #30), so chains of rules stop at AppEvents.MaxDepth.</param>
    private async Task<PlatformAutomationJobRun> RunRuleLockedAsync(Guid ruleId, string triggerSource, CancellationToken ct, RuleRecord? record = null, int depth = 0)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SamSyncDbContext>();
        try
        {
            return await RunRuleWithAsync(db, scope.ServiceProvider.GetRequiredService<IMessageBus>(), scope.ServiceProvider, ruleId, triggerSource, record, depth, ct);
        }
        finally
        {
            // The context goes back to a pool
            db.AutomationRuleId = null;
            db.AutomationDepth = 0;
        }
    }

    private async Task<PlatformAutomationJobRun> RunRuleWithAsync(
        SamSyncDbContext db, IMessageBus bus, IServiceProvider services, Guid ruleId, string triggerSource, RuleRecord? record, int depth, CancellationToken ct)
    {
        await EnsureBootstrappedAsync(ct);

        var rule = await db.AutomationRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct)
            ?? throw new KeyNotFoundException($"Automation rule '{ruleId}' was not found.");
        // Events raised by what this run changes carry the rule, so it never starts itself again
        db.AutomationRuleId = rule.Id;
        db.AutomationDepth = depth + 1;

        var run = new PlatformAutomationJobRun
        {
            Id = Guid.NewGuid(),
            JobName = rule.IsBuiltIn ? rule.JobKey : $"rule:{rule.Name}",
            TargetApp = rule.TargetApp,
            RuleId = rule.Id,
            TriggerSource = triggerSource,
            Status = "Running",
            StartedAt = DateTimeOffset.UtcNow
        };
        // Over its hourly limit the run is skipped; the rule's last run is left as it was
        if (!await RuleRunLimit.TryStartAsync(db, rule, run, ct)) return run;

        try
        {
            if (rule.TriggerType == InboundPayload.Trigger)
                throw new InvalidOperationException("This rule runs only when its API call arrives.");

            var (summary, publishedNotification) = rule.IsBuiltIn
                ? await ExecuteBuiltInHandlerAsync(rule.JobKey, run.Id, rule.ConditionsJson, db, bus, ct)
                : await ExecuteCustomActionsAsync(rule, run.Id, db, bus, ct, services: services, record: record);

            var now = DateTimeOffset.UtcNow;
            run.Status = "Succeeded";
            run.FinishedAt = now;
            // Which record, never its fields: they may hold personal data
            run.SummaryJson = JsonSerializer.Serialize(record is null ? summary : new { record.EventType, recordId = record.EntityId, result = summary }, JsonOptions);

            rule.LastRunAt = now;
            rule.LastRunStatus = "Succeeded";
            rule.UpdatedAt = now;

            await db.SaveChangesAsync(ct);

            if (publishedNotification)
            {
                WakeNotifyEngineFireAndForget();
            }

            return run;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            run.Status = "Failed";
            run.FinishedAt = now;
            run.SummaryJson = JsonSerializer.Serialize(new { error = ex.Message }, JsonOptions);

            rule.LastRunAt = now;
            rule.LastRunStatus = "Failed";
            rule.UpdatedAt = now;

            await db.SaveChangesAsync(ct);
            return run;
        }
    }

    /// <summary>Issue #176: one digest per owner, in the app and by email where the person has email alerts on.</summary>
    private async Task<(object Summary, bool PublishedNotification)> RunWeeklyDigestAsync(
        string conditionsJson,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct)
    {
        var digests = await WeeklyDigest.BuildForRuleAsync(db, conditionsJson, DateTimeOffset.UtcNow, ct);

        var siteUrl = configuration["SAMSYNC_SITE_URL"];
        foreach (var digest in digests)
        {
            var (text, html) = WeeklyDigest.Render(digest, siteUrl);
            await bus.PublishAsync("samsync", "samsync.digest.weekly", new
            {
                recipientUserId = digest.UserId,
                title = "Your weekly digest",
                message = WeeklyDigest.Summary(digest),
                deepLinkUrl = "/",
                channels = new[] { "in_app" },
                emailText = text,
                emailHtml = html
            }, ct: ct);
        }

        await db.SaveChangesAsync(ct);
        return (new { digests = digests.Count }, digests.Count > 0);
    }

    /// <summary>Issue #665: one email per person each morning. Nothing is added to the bell.</summary>
    private async Task<(object Summary, bool PublishedNotification)> RunDailyDigestAsync(SamSyncDbContext db, CancellationToken ct)
    {
        var dealtWith = new List<PlatformNotification>();
        var digests = await DailyDigest.BuildAsync(db, DateTimeOffset.UtcNow, ct, dealtWith);

        var siteUrl = configuration["SAMSYNC_SITE_URL"];
        foreach (var digest in digests)
        {
            var (text, html) = WeeklyDigest.Render(digest, siteUrl);
            db.OutboxEvents.Add(PostgresOutboxMessageBus.NewEvent("samsync", "samsync.digest.daily", new
            {
                recipientUserId = digest.UserId,
                title = "Your daily digest",
                message = WeeklyDigest.Summary(digest),
                emailOnly = true,
                emailText = text,
                emailHtml = html
            }));
        }

        // One save, so one transaction: the emails are queued and their items marked as sent, or neither
        foreach (var n in dealtWith) n.DigestPending = false;
        await db.SaveChangesAsync(ct);
        return (new { digests = digests.Count }, digests.Count > 0);
    }

    /// <summary>Issue #485: finds groups of open cases across customers that may be one problem. People accept or dismiss them in Sync.</summary>
    private async Task<(object Summary, bool PublishedNotification)> RunProblemSuggestionsAsync(SamSyncDbContext db, CancellationToken ct)
    {
        // Issue #682: vectors first, so this run can match by meaning. A model failure never stops the rules.
        if (matching is not null)
        {
            try { await matching.UpdateVectorsAsync(db, DateTimeOffset.UtcNow, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("AI problem matching failed: {Error}", ex.GetType().Name);
            }
        }
        var (open, added) = await ProblemSuggestions.RefreshAsync(db, DateTimeOffset.UtcNow, ct);
        return (new { open, added }, false);
    }

    /// <summary>
    /// Issue #180: one notification per champion or decision maker at risk, to the account's owner or, with none, the Leads (no Leads at
    /// all: the Admins, as escalations do), with its record in the audit log. The first run only records what is already at risk.
    /// </summary>
    private static async Task<(object Summary, bool PublishedNotification)> RunStakeholderAlertsAsync(SamSyncDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var alerts = await StakeholderAlerts.FindAsync(db, now, ct);
        var baseline = !await db.AuditLogs.AnyAsync(a => a.Action == StakeholderAlerts.Baseline, ct);
        var leads = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null && u.AppRole == "Lead")
            .Select(u => u.Id)
            .ToListAsync(ct);
        void Record(string action, Guid? contactId, object diff) => db.AuditLogs.Add(new SharedAuditLog
        {
            Id = Guid.NewGuid(), SourceApp = "samsync", Action = action, EntitySchema = "shared", EntityTable = "contacts",
            EntityId = contactId, DiffJson = JsonSerializer.Serialize(diff, JsonOptions), OccurredAt = now
        });
        if (baseline) Record(StakeholderAlerts.Baseline, null, new { atRisk = alerts.Count });
        // Issue #28: publishing saves, so the record of what was sent is written with its notification
        foreach (var alert in alerts)
        {
            List<Guid> to = alert.OwnerUserId is { } owner ? [owner] : leads;
            Record(StakeholderAlerts.Sent, alert.ContactId, new { alert.Reason, alert.Since, alert.AccountId, notified = to, baseline });
            if (baseline) continue;
            await bus.PublishAsync("samsync", "samsync.stakeholder.at_risk", new
            {
                recipientUserIds = to.Count > 0 ? to : null,
                recipientRoles = to.Count > 0 ? null : new[] { "Lead", "Admin" },
                title = alert.Title,
                message = alert.Message,
                deepLinkUrl = $"/accounts/{alert.AccountId}"
            }, ct: ct);
        }

        await db.SaveChangesAsync(ct);
        return (new { alerted = baseline ? 0 : alerts.Count, baseline = baseline ? alerts.Count : 0 }, !baseline && alerts.Count > 0);
    }

    /// <summary>
    /// Issue #179 (owner decision): a QBR or plan item review is reminded in the app <see cref="AccountPlans.ReminderDays"/> days
    /// before it is due (or at once if that has passed), once per due date. It goes to the QBR or item owner, else the
    /// account's SAM Support person (<see cref="Escalations.OwnerOf"/>), else all Leads.
    /// </summary>
    private static async Task<(object Summary, bool PublishedNotification)> RunAccountPlanRemindersAsync(SamSyncDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var today = LondonClock.Today();
        var dueBy = today.AddDays(AccountPlans.ReminderDays);
        var due = await AccountPlans.QbrsDueByAsync(db, dueBy, today, null, ct);
        due.AddRange(await AccountPlans.ReviewsDueByAsync(db, dueBy, null, ct));

        var accountIds = due.Select(o => o.AccountId).Distinct().ToList();
        var plans = await db.AccountPlans.Where(p => accountIds.Contains(p.AccountId)).ToDictionaryAsync(p => p.AccountId, ct);
        var itemIds = due.Select(o => o.ItemId).OfType<Guid>().ToList();
        var items = await db.AccountPlanItems.Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.ArchivedAt == null).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var lookups = await db.LookupCatalog.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.DisplayName, ct);
        var samSupport = (await db.AccountProfiles.AsNoTracking().Where(p => accountIds.Contains(p.AccountId) && p.ArchivedAt == null).ToListAsync(ct))
            .Select(p => (p.AccountId, Owner: Escalations.OwnerOf(p, lookups, users).Id))
            .Where(x => x.Owner is Guid id && users.ContainsKey(id))
            .ToDictionary(x => x.AccountId, x => x.Owner!.Value);

        var sent = 0;
        foreach (var d in due)
        {
            if (d.ItemId is Guid itemId)
            {
                if (items[itemId].RemindedDue == d.DueDate) continue;
                items[itemId].RemindedDue = d.DueDate;
            }
            else
            {
                if (plans[d.AccountId].QbrRemindedDue == d.DueDate) continue;
                plans[d.AccountId].QbrRemindedDue = d.DueDate;
            }
            Guid? person = d.OwnerUserId is Guid o && users.ContainsKey(o) ? o : samSupport.TryGetValue(d.AccountId, out var s) ? s : null;
            var what = d.ItemId is null ? "QBR" : $"{d.Kind} review";
            var state = d.DueDate < today ? "overdue" : "due";
            // Issue #28: publishing saves, so the reminder and the note that it was sent are written together
            await bus.PublishAsync("samsync", d.ItemId is null ? "samsync.account_plan.qbr_due" : "samsync.account_plan.review_due", new
            {
                recipientUserId = person,
                // Nobody to name: all Leads (the notify engine also falls back to them if the person has gone by delivery)
                recipientRoles = new[] { "Lead" },
                channels = new[] { "in_app" },
                accountId = d.AccountId,
                title = $"{what} {state}: {d.AccountName}",
                message = d.ItemId is null
                    ? $"The QBR for {d.AccountName} is due on {d.DueDate:d MMM yyyy}."
                    : $"\"{d.Title}\" on {d.AccountName}'s account plan is due for review on {d.DueDate:d MMM yyyy}.",
                deepLinkUrl = $"/accounts/{d.AccountId}?tab=plan",
            }, ct: ct);
            sent++;
        }
        return (new { due = due.Count, sent }, sent > 0);
    }

    private async Task<(object Summary, bool PublishedNotification)> ExecuteBuiltInHandlerAsync(
        string jobKey,
        Guid runId,
        string conditionsJson,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct)
    {
        return jobKey.ToLowerInvariant() switch
        {
            "renewals.expiry_check" => await RunRenewalsExpiryCheckAsync(conditionsJson, db, bus, ct),
            "consultancy.task_spawner" => await RunConsultancyTaskSpawnerAsync(conditionsJson, db, bus, ct),
            "consultancy.project_chaser" => await RunConsultancyChaserAsync(conditionsJson, db, bus, ct),
            "consultancy.project_closer" => await RunConsultancyCloserAsync(conditionsJson, db, ct),
            Escalations.JobKey => await RunEscalationCheckAsync(conditionsJson, db, bus, ct),
            WeeklyDigest.JobKey => await RunWeeklyDigestAsync(conditionsJson, db, bus, ct),
            NotificationTypes.DailyDigestJob => await RunDailyDigestAsync(db, ct),
            ProblemSuggestions.JobKey => await RunProblemSuggestionsAsync(db, ct),
            StakeholderAlerts.JobKey => await RunStakeholderAlertsAsync(db, bus, ct),
            AccountPlans.JobKey => await RunAccountPlanRemindersAsync(db, bus, ct),
            RenewalDecisions.JobKey => await RenewalDecisions.RunAsync(conditionsJson, db, bus, LondonClock.Today(), ct),
            QbrPacks.JobKey => await QbrPacks.RunAsync(conditionsJson, db, bus, LondonClock.Today(), ct),
            ContractHoursAlerts.JobKey => await ContractHoursAlerts.RunAsync(conditionsJson, db, bus, LondonClock.Today(), ct),
            UsageAnomalies.JobKey => await UsageAnomalies.RunAsync(db, bus, LondonClock.Today(), ct),
            VendorAuditReminders.JobKey => await VendorAuditReminders.RunAsync(db, bus, LondonClock.Today(), ct),
            Retention.JobKey => await RetentionJob.RunAsync(db, configuration.GetConnectionString("Demo"), DateTimeOffset.UtcNow, ct),
            _ => await RunSyncWatermarkAsync(jobKey, runId, db, ct)
        };
    }

    private static async Task<(object Summary, bool PublishedNotification)> RunRenewalsExpiryCheckAsync(
        string conditionsJson,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct)
    {
        var today = LondonClock.Today();
        var now = DateTimeOffset.UtcNow;

        var due = await RuleRecords.DueRenewalsAsync(db, conditionsJson, ct);

        foreach (var renewal in due)
        {
            renewal.IsExpired = true;
            renewal.UpdatedAt = now;
        }

        // Issue #28: publishing saves, so the expiry and its notification are written together
        var notified = false;
        if (due.Count > 0)
        {
            await bus.PublishAsync("samsync", "samsync.renewal.expired", new
            {
                expiredCount = due.Count,
                recipientRoles = new[] { "Admin", "Lead" },
                title = "Expired Renewals Marked",
                message = $"{due.Count} customer renewal(s) passed their end date and were marked expired.",
                deepLinkUrl = "/accounts"
            }, ct: ct);
            notified = true;
        }

        await db.SaveChangesAsync(ct);

        // db/163: untick managed service where the SAM Intelligence product's renewal has ended by date
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlRawAsync("SELECT samsync.recompute_managed_services()", ct);

        var includeRollup = !TryReadBoolCondition(conditionsJson, "includeAccountRollup", out var flag) || flag;
        var updatedProfiles = 0;
        if (includeRollup)
        {
            var activeRenewals = await db.AccountRenewals.AsNoTracking()
                .Where(r => !r.IsExpired && r.ArchivedAt == null)
                .ToListAsync(ct);

            // Only the next renewal date: the device count is typed by hand or filled from Snow Atlas, never summed from renewals (issue #435)
            var nextByAccount = activeRenewals
                .GroupBy(r => r.AccountId)
                .ToDictionary(g => g.Key, g => g.Min(x => x.EndDate));

            var profiles = await db.AccountProfiles
                .Where(p => p.ArchivedAt == null)
                .ToListAsync(ct);

            foreach (var profile in profiles)
            {
                if (nextByAccount.TryGetValue(profile.AccountId, out var nextDate))
                {
                    if (profile.NextRenewalDate != nextDate)
                    {
                        profile.NextRenewalDate = nextDate;
                        profile.UpdatedAt = now;
                        updatedProfiles++;
                    }
                }
            }

            if (updatedProfiles > 0)
            {
                await db.SaveChangesAsync(ct);
            }
        }

        return (new
        {
            checkedDate = today.ToString("yyyy-MM-dd"),
            markedExpiredCount = due.Count,
            accountProfilesUpdated = updatedProfiles
        }, notified);
    }

    private static async Task<(object Summary, bool PublishedNotification)> RunConsultancyTaskSpawnerAsync(
        string conditionsJson,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct)
    {
        var (projects, toSeed) = await ProjectsToSeedAsync(db, conditionsJson, ct);

        var now = DateTimeOffset.UtcNow;
        var spawnedTasks = 0;
        var touchedProjects = 0;

        foreach (var project in toSeed)
        {
            var templates = GetTaskTemplates(project.WorkTypeCode);
            foreach (var (taskName, hours) in templates)
            {
                db.ConsultancyTasks.Add(new SamConsultancyTask
                {
                    Id = Guid.NewGuid(),
                    ProjectId = project.Id,
                    AssignedUserId = project.ConsultantUserId,
                    TaskName = taskName,
                    StatusCode = "New",
                    EstimatedHours = hours,
                    BookedAt = project.BookedAt,
                    CreatedAt = now,
                    UpdatedAt = now
                });
                spawnedTasks++;
            }

            touchedProjects++;
        }

        if (spawnedTasks > 0)
        {
            await bus.PublishAsync("samsync", "samsync.consultancy.tasks_spawned", new
            {
                projectsSeeded = touchedProjects,
                tasksCreated = spawnedTasks,
                recipientRoles = new[] { "Admin", "Lead", "Consultant", "CJT" },
                title = "Consultancy Tasks Auto-Spawned",
                message = $"Automation created {spawnedTasks} checklist task(s) across {touchedProjects} project(s).",
                deepLinkUrl = "/tasks"
            }, ct: ct);
            await db.SaveChangesAsync(ct);
        }

        return (new
        {
            scannedProjects = projects,
            projectsSeeded = touchedProjects,
            tasksCreated = spawnedTasks
        }, spawnedTasks > 0);
    }

    internal static async Task<(int Scanned, List<SamConsultancyProject> ToSeed)> ProjectsToSeedAsync(
        SamSyncDbContext db, string conditionsJson, CancellationToken ct)
    {
        TryReadStringCondition(conditionsJson, "workType", out var workType);
        var projects = (await RuleRecords.ProjectsAsync(db, conditionsJson, ct))
            .Where(p => p.StatusCode != "Completed"
                && (string.IsNullOrWhiteSpace(workType) || string.Equals(p.WorkTypeCode, workType, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var seeded = await RuleRecords.ProjectsWithTasksAsync(db, ct);
        return (projects.Count, projects.Where(p => !seeded.Contains(p.Id)).ToList());
    }

    internal static bool OnlyChargeable(string conditionsJson)
        => !TryReadBoolCondition(conditionsJson, "onlyChargeable", out var flag) || flag;

    private static async Task<(object Summary, bool PublishedNotification)> RunConsultancyChaserAsync(
        string conditionsJson,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var projects = await RuleRecords.ProjectsAsync(db, conditionsJson, ct);
        var (overdue, uninvoiced) = RuleRecords.Chase(projects, OnlyChargeable(conditionsJson), now);
        var (overdueBooked, uninvoicedCompleted) = (overdue.Count, uninvoiced.Count);

        var notified = false;
        if (overdueBooked > 0 || uninvoicedCompleted > 0)
        {
            await bus.PublishAsync("samsync", "samsync.consultancy.chaser", new
            {
                overdueBooked,
                uninvoicedCompleted,
                recipientRoles = new[] { "Admin", "Lead", "CJT" },
                title = "Consultancy Chaser Summary",
                message = $"{overdueBooked} booked project(s) due/overdue; {uninvoicedCompleted} completed project(s) awaiting invoicing.",
                deepLinkUrl = "/consultancy"
            }, ct: ct);
            notified = true;
        }

        return (new
        {
            checkedProjects = projects.Count,
            overdueBooked,
            uninvoicedCompleted
        }, notified);
    }

    private static async Task<(object Summary, bool PublishedNotification)> RunConsultancyCloserAsync(
        string conditionsJson,
        SamSyncDbContext db,
        CancellationToken ct)
    {
        var readyToClose = RuleRecords.ReadyToClose(await RuleRecords.ProjectsAsync(db, conditionsJson, ct)).ToList();

        if (readyToClose.Count > 0)
        {
            db.AuditLogs.Add(new SharedAuditLog
            {
                Id = Guid.NewGuid(),
                SourceApp = "samsync",
                Action = "ConsultancyCloserChecked",
                EntitySchema = "samsync",
                EntityTable = "consultancy_projects",
                DiffJson = JsonSerializer.Serialize(new { readyToCloseCount = readyToClose.Count }, JsonOptions),
                OccurredAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
        }

        return (new { readyToCloseCount = readyToClose.Count }, false);
    }

    /// <summary>
    /// Issue #150: reads ServiceNow journals for the last reply from our team, then tells the Leads of each owner's team (all Leads
    /// when there are none) about cases past their limit. Once per quiet spell; again only after an acknowledgement and another full limit.
    /// </summary>
    private async Task<(object Summary, bool PublishedNotification)> RunEscalationCheckAsync(
        string conditionsJson,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        using (var scope = scopeFactory.CreateScope())
            await CaseResponses.RefreshAsync(db, scope.ServiceProvider.GetRequiredService<ICaseJournalReader>(), EscalationThresholds.Parse(conditionsJson), now, ct);
        var (items, due) = await RuleRecords.EscalationsAsync(db, conditionsJson, now, ct);
        var leads = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.ArchivedAt == null && u.AppRole == "Lead")
            .Select(u => new { u.Id, u.TeamName })
            .ToListAsync(ct);
        var leadList = leads.Select(l => (l.Id, (string?)l.TeamName)).ToList();

        static string Describe(IReadOnlyList<EscalationItem> list) => list.Count == 1
            ? $"{list[0].AccountName}: {list[0].Title} has had no reply from our team for {list[0].HoursQuiet:0.#} working hours (limit {list[0].LimitHours:0.#}{(list[0].IsHot ? ", HOT customer" : "")})."
            : $"{list.Count} open cases have had no reply from our team within their limit.";

        // Issue #28: publishing saves, so the record of what was sent is written with its notification
        foreach (var group in due.GroupBy(i => string.Join(",", Escalations.LeadsFor(i, leadList).Order())))
        {
            var list = group.ToList();
            var to = Escalations.LeadsFor(list[0], leadList);
            foreach (var item in list)
            {
                db.AuditLogs.Add(new SharedAuditLog
                {
                    Id = Guid.NewGuid(),
                    SourceApp = "samsync",
                    Action = Escalations.LeadNotified,
                    EntitySchema = "shared",
                    EntityTable = "cases",
                    EntityId = item.Id,
                    DiffJson = JsonSerializer.Serialize(new { item.LastResponse, item.HoursQuiet, item.LimitHours, item.OwnerUserId, notified = to }, JsonOptions),
                    OccurredAt = now
                });
            }
            await bus.PublishAsync("samsync", "samsync.escalation.lead", new
            {
                // No Leads at all: the Admins (Lead too, for one made since); the notifier no longer widens by itself (issue #492)
                recipientUserIds = to.Count > 0 ? to : null,
                recipientRoles = to.Count > 0 ? null : new[] { "Lead", "Admin" },
                title = list.Count == 1 ? "Case escalated" : "Cases escalated",
                message = Describe(list),
                deepLinkUrl = list.Count == 1 ? list[0].Link : "/reporting?tab=escalations"
            }, ct: ct);
        }

        await db.SaveChangesAsync(ct);
        return (new { overdue = items.Count, escalated = due.Count }, due.Count > 0);
    }

    private static async Task<(object Summary, bool PublishedNotification)> RunSyncWatermarkAsync(
        string integrationName,
        Guid runId,
        SamSyncDbContext db,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var watermark = await db.SyncWatermarks.FirstOrDefaultAsync(w => w.IntegrationName == integrationName, ct);
        if (watermark is null)
        {
            watermark = new PlatformSyncWatermark
            {
                Id = Guid.NewGuid(),
                IntegrationName = integrationName
            };
            db.SyncWatermarks.Add(watermark);
        }

        watermark.RunId = runId.ToString("N");
        watermark.Status = "Idle";
        watermark.LastAttemptAt = now;
        watermark.LastSuccessfulSyncAt = now;
        watermark.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        return (new { integration = integrationName, watermarkUpdatedAt = now }, false);
    }

    public static async Task<(object Summary, bool PublishedNotification)> ExecuteCustomActionsAsync(
        PlatformAutomationRule rule,
        Guid runId,
        SamSyncDbContext db,
        IMessageBus bus,
        CancellationToken ct,
        RuleSubject? subject = null,
        IServiceProvider? services = null,
        RuleRecord? record = null)
    {
        var actionResults = new List<object>();
        var publishedNotification = false;

        var actionsJson = string.IsNullOrWhiteSpace(rule.ActionsJson) ? "[]" : rule.ActionsJson;
        // Issue #30: {{customer}}, {{caseNumber}}... from the record the run is about, whose case or customer the record actions change
        subject ??= record?.Subject;
        if (record is not null) actionsJson = InboundPayload.Render(actionsJson, record.Values);
        using var doc = JsonDocument.Parse(actionsJson);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var actionEl in doc.RootElement.EnumerateArray())
            {
                if (actionEl.ValueKind != JsonValueKind.Object) continue;

                var type = ReadJsonString(actionEl, "type")?.ToLowerInvariant() ?? "notify";
                switch (type)
                {
                    case "mark_expired_renewals":
                    {
                        var (res, notified) = await RunRenewalsExpiryCheckAsync(rule.ConditionsJson, db, bus, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result = res });
                        break;
                    }
                    case "spawn_tasks":
                    {
                        var (res, notified) = await RunConsultancyTaskSpawnerAsync(rule.ConditionsJson, db, bus, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result = res });
                        break;
                    }
                    case "project_chaser":
                    {
                        var (res, notified) = await RunConsultancyChaserAsync(rule.ConditionsJson, db, bus, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result = res });
                        break;
                    }
                    case "project_closer":
                    {
                        var (res, notified) = await RunConsultancyCloserAsync(rule.ConditionsJson, db, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result = res });
                        break;
                    }
                    case "sync_watermark":
                    {
                        var integration = ReadJsonString(actionEl, "integrationName") ?? $"rule.{rule.Id:N}";
                        var (res, notified) = await RunSyncWatermarkAsync(integration, runId, db, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result = res });
                        break;
                    }
                    case "notify":
                    {
                        var title = ReadJsonString(actionEl, "title") ?? rule.Name;
                        var message = ReadJsonString(actionEl, "message")
                                      ?? $"Automation rule '{rule.Name}' executed.";
                        var deepLink = ReadJsonString(actionEl, "deepLinkUrl");
                        var audience = ReadJsonString(actionEl, "audience")?.ToLowerInvariant() ?? "roles";
                        var roles = ReadJsonStringArray(actionEl, "roles");
                        Guid? person = audience switch
                        {
                            "user" => Guid.TryParse(ReadJsonString(actionEl, "userId"), out var id) ? id : null,
                            "owner" => subject is null ? null : (await RuleActions.OwnerOfAsync(db, subject, ct))?.Id,
                            _ => null
                        };
                        if (audience is "user" or "owner" && person is null)
                        {
                            actionResults.Add(new { type, audience, status = "Skipped (nobody to notify)" });
                            break;
                        }

                        await bus.PublishAsync(rule.TargetApp, "samsync.automation.rule_triggered", new
                        {
                            broadcastAll = audience == "all",
                            recipientUserId = person,
                            recipientRoles = audience == "all" || person is not null ? null : (roles.Length > 0 ? roles : new[] { "Admin", "Lead" }),
                            title,
                            message,
                            deepLinkUrl = deepLink,
                            causedByRuleId = rule.Id
                        }, ct: ct);

                        publishedNotification = true;
                        actionResults.Add(new { type, title, audience });
                        break;
                    }
                    case "send_email" or "call_webhook":
                    {
                        var (result, notified) = await RuleOutsideActions.RunAsync(db, bus, services, rule, runId, actionEl, subject, dryRun: false, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result });
                        break;
                    }
                    case "create_task" or "set_field" or "add_note" or "escalate" or "flag_hot" or "servicenow_case" or "start_playbook":
                    {
                        var (result, notified) = await RuleActions.RunAsync(db, bus, rule, actionEl, subject, dryRun: false, ct);
                        publishedNotification |= notified;
                        actionResults.Add(new { type, result });
                        break;
                    }
                    default:
                    {
                        actionResults.Add(new { type, status = "Skipped (unknown action type)" });
                        break;
                    }
                }
            }
        }

        return (new { ruleId = rule.Id, ruleName = rule.Name, actionsExecuted = actionResults.Count, results = actionResults }, publishedNotification);
    }

    internal void WakeNotifyEngineFireAndForget()
    {
        if (string.IsNullOrWhiteSpace(_notifyEngineUrl)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{_notifyEngineUrl}/api/outbox/process");
                if (!string.IsNullOrEmpty(_internalKey))
                {
                    req.Headers.Add("X-Internal-Key", _internalKey);
                }
                var client = httpClientFactory.CreateClient("notify-wake");
                using var _ = await client.SendAsync(req, cts.Token);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "NotifyEngine wake-up from Automation Engine did not complete (outbox polling remains active).");
            }
        });
    }

    internal static IReadOnlyList<(string TaskName, int EstimatedHours)> GetTaskTemplates(string? workType)
    {
        return (workType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "healthcheck" => new[]
            {
                ("Pre-Engagement Discovery & Access Check", 2),
                ("Platform Telemetry & License Audit", 6),
                ("Draft Healthcheck Recommendations", 4),
                ("Customer Executive Sign-Off Presentation", 2)
            },
            "implementation" => new[]
            {
                ("Kick-Off & Architecture Design Workshop", 4),
                ("Core Server / Connector Deployment", 8),
                ("Discovery & Inventory Source Integration", 6),
                ("UAT Validation & Knowledge Transfer", 4),
                ("Production Handover & Closure", 2)
            },
            "migration" => new[]
            {
                ("Legacy Platform Inventory & Baseline", 4),
                ("Target Environment Provisioning", 6),
                ("Data & Connector Migration Cutover", 8),
                ("Agent / Inventory Re-Pointing", 6),
                ("Parity Reconciliation & Verification", 4),
                ("Legacy Environment Decommission", 2)
            },
            "upgrade" => new[]
            {
                ("Pre-Upgrade Snapshot & Compatibility Check", 2),
                ("Staging Upgrade & Smoke Tests", 4),
                ("Production Maintenance Window Upgrade", 4),
                ("Connector & Data Feed Verification", 2),
                ("Post-Upgrade Sign-Off", 2)
            },
            _ => new[]
            {
                ("Scoping & Requirements Review", 2),
                ("Statement of Work & Effort Estimate", 2)
            }
        };
    }

    private static bool TryReadBoolCondition(string? json, string key, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    value = prop.Value.GetBoolean();
                    return true;
                }
            }
        }
        catch
        {
            // Ignore malformed condition JSON
        }
        return false;
    }

    private static bool TryReadStringCondition(string? json, string key, out string? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            value = ReadJsonString(doc.RootElement, key);
            return value is not null;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadJsonString(JsonElement obj, string key)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.String)
            {
                var v = prop.Value.GetString();
                return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            }
        }
        return null;
    }

    private static string[] ReadJsonStringArray(JsonElement obj, string key)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Array)
            {
                return prop.Value.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString()?.Trim())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Cast<string>()
                    .ToArray();
            }
        }
        return [];
    }
}
