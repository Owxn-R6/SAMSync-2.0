using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;

namespace SamSync.Automation;

public static class AutomationBootstrap
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task EnsureSchemaAndSeedAsync(
        SamSyncDbContext db,
        ILogger logger,
        CancellationToken ct,
        IJobLock? jobLock = null)
    {
        // The table is db/006's: the engine signs in as its own login (issue #37), which may not create tables
        var existingBuiltIns = await db.AutomationRules
            .Where(r => r.IsBuiltIn)
            .Select(r => r.JobKey)
            .ToListAsync(ct);

        var existingSet = new HashSet<string>(existingBuiltIns, StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.UtcNow;

        var seeds = new[]
        {
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Renewal Expiry & Account Rollup",
                Description = "Marks past-due active renewals as expired, recalculates account next-renewal dates, and alerts Leads/Admins.",
                TargetApp = "samsync",
                JobKey = "renewals.expiry_check",
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 60,
                ConditionsJson = JsonSerializer.Serialize(new { includeAccountRollup = true }, JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "mark_expired_renewals", label = "Expire past-due renewals & sync account rollups" },
                    new { type = "notify", label = "Notify Admins & Leads on expired renewals", audience = "roles", roles = new[] { "Admin", "Lead" }, deepLinkUrl = "/accounts" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Consultancy Task Auto-Spawner",
                Description = "Creates standard consultancy checklist tasks by work type (Healthcheck, Implementation, Migration, Upgrade, Scoping) for projects without tasks.",
                TargetApp = "samsync",
                JobKey = "consultancy.task_spawner",
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 15,
                ConditionsJson = JsonSerializer.Serialize(new { onlyMissingTasks = true }, JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "spawn_tasks", label = "Spawn checklist tasks by work type" },
                    new { type = "notify", label = "Alert Consultants & CJT when tasks spawn", audience = "roles", roles = new[] { "Admin", "Lead", "Consultant", "CJT" }, deepLinkUrl = "/tasks" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Consultancy & Invoice Chaser",
                Description = "Scans booked projects past their booked date and completed chargeable uninvoiced projects, then dispatches chaser notifications.",
                TargetApp = "samsync",
                JobKey = "consultancy.project_chaser",
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                ConditionsJson = JsonSerializer.Serialize(new { onlyChargeable = true }, JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "project_chaser", label = "Scan overdue booked & uninvoiced projects" },
                    new { type = "notify", label = "Send chaser alert to CJT & Leads", audience = "roles", roles = new[] { "Admin", "Lead", "CJT" }, deepLinkUrl = "/consultancy" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Consultancy Project Auto-Closer",
                Description = "Checks completed projects that are invoiced or non-chargeable and logs closure readiness in the audit trail.",
                TargetApp = "samsync",
                JobKey = "consultancy.project_closer",
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                ConditionsJson = "{}",
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "project_closer", label = "Audit completed & invoiced projects for closure" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Case Response Escalation",
                Description = "Tells the Leads of the owner's team when an open ServiceNow case has had no reply from our team within its limit (working hours by priority, half for HOT customers).",
                TargetApp = "samsync",
                JobKey = Escalations.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 15,
                ConditionsJson = JsonSerializer.Serialize(new EscalationThresholds(), JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Notify the Leads of the owner's team", audience = "roles", roles = new[] { "Lead" }, deepLinkUrl = "/reporting?tab=escalations" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Weekly Owner Digest",
                Description = "Sends each owner what needs action on their customers. Renewals ending within renewalDays with no notice served are listed.",
                TargetApp = "samsync",
                JobKey = WeeklyDigest.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 10080,
                // Mondays 07:30 UK
                ScheduleCron = "30 7 * * 1",
                ConditionsJson = JsonSerializer.Serialize(new DigestSettings(), JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Send each owner their digest", deepLinkUrl = "/" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Daily Digest",
                Description = "Emails each person, on weekday mornings, the notification emails held since the last digest, with what My work has for them today. Off until an admin turns it on.",
                TargetApp = "samsync",
                JobKey = NotificationTypes.DailyDigestJob,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = "{}",
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Email each person their digest", deepLinkUrl = "/" }
                }, JsonOptions),
                // Issue #703: no new email until an admin turns it on
                IsEnabled = false,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Problem Suggestions",
                Description = "Looks for open cases from the last 30 days across two or more customers with similar short descriptions, the same category or the same error, and lists them on the Problems page to accept or dismiss.",
                TargetApp = "samsync",
                JobKey = ProblemSuggestions.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 60,
                ConditionsJson = "{}",
                ActionsJson = "[]",
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Champion and Decision Maker Alerts",
                Description = "Tells the account's owner (the Leads when it has none) when a champion or decision maker is removed, is inactive in ServiceNow, or hasn't used the application for the health score's \"inactive after\" days. Once each time; the first run only records what is already at risk.",
                TargetApp = "samsync",
                JobKey = StakeholderAlerts.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                ConditionsJson = "{}",
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Notify the account's owner, else the Leads", deepLinkUrl = "/accounts" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Account Plan Reminders",
                Description = "Reminds in the app 14 days before an account's QBR or a plan item's review is due: the owner, else the account's SAM Support person, else all Leads. Once per due date.",
                TargetApp = "samsync",
                JobKey = AccountPlans.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = "{}",
                ActionsJson = "[]",
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Renewal Decision Due",
                Description = "Reminds in the app when a customer must decide about a renewal within the months set here (6 to start with): the renewal's owner, else all Leads. The decide-by day is from the service's notice, or the end date when none is recorded. Once per decide-by day; skips renewals already answered, renewed or lost. Off until an admin turns it on.",
                TargetApp = "samsync",
                JobKey = RenewalDecisions.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = JsonSerializer.Serialize(new RenewalDecisionSettings(), JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Remind the renewal's owner, else the Leads", deepLinkUrl = "/accounts" }
                }, JsonOptions),
                // Issue #549: a template to turn on, not a change in what everyone gets
                IsEnabled = false,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "QBR Pack Ready",
                Description = "The days set here (14 to start with) before an account plan's next QBR, tells the QBR owner in the app (all Leads when there is none) that the QBR pack is ready and notes it in the account's activity log. The pack downloads as a PDF from the account plan, showing money only to finance roles. Once per due date; nothing is emailed. Off until an admin turns it on.",
                TargetApp = "samsync",
                JobKey = QbrPacks.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = JsonSerializer.Serialize(new QbrPackSettings(), JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Tell the QBR owner, else the Leads", deepLinkUrl = "/accounts" }
                }, JsonOptions),
                // Issue #554: a template to turn on, not a change in what everyone gets
                IsEnabled = false,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Contract Hours Running Low",
                Description = "Tells the account's owner (the Leads when it has none) when less than the percent set here (20 to start with) of the contract's hours for this period is left. Once per period. Off until an admin turns it on.",
                TargetApp = "samsync",
                JobKey = ContractHoursAlerts.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = JsonSerializer.Serialize(new ContractHoursAlertSettings(), JsonOptions),
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Tell the account's owner, else the Leads", deepLinkUrl = "/accounts" }
                }, JsonOptions),
                // Issue #552: a template to turn on, not a change in what everyone gets
                IsEnabled = false,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Vendor Audit Milestone Reminders",
                Description = "Reminds in the app when a vendor audit's key date has passed and isn't marked done: the account's SAM Support person, else all Leads. Once per due date; skips closed audits. Off until an admin turns it on.",
                TargetApp = "samsync",
                JobKey = VendorAuditReminders.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = "{}",
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Remind the account's SAM Support person, else the Leads", deepLinkUrl = "/accounts" }
                }, JsonOptions),
                // Issue #555: off by default, like #549's
                IsEnabled = false,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Licence and Device Anomaly Alerts",
                Description = "Compares each customer's newest device and licence shortfall counts with their own recent readings and, when a change is unusual, tells the account's owner (the Leads when it has none) in the app what changed and by how much. Once per change; stale or failed reads are ignored. Off until an admin turns it on.",
                TargetApp = "samsync",
                JobKey = UsageAnomalies.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 08:00 UK, after the morning's readings
                ScheduleCron = "0 8 * * *",
                ConditionsJson = "{}",
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Tell the account's owner, else the Leads", deepLinkUrl = "/accounts" }
                }, JsonOptions),
                // Issue #682: every new feature of this kind is off until an admin turns it on
                IsEnabled = false,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            },
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Data Retention",
                Description = "Anonymises or deletes personal data older than the retention schedule, for each data set switched on in the Admin console's Retention settings (all off to start with), on the live and demo databases. Accounts under legal hold are left alone. One audit entry per run, with counts only.",
                TargetApp = "samsync",
                JobKey = Retention.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 02:30 UK
                ScheduleCron = "30 2 * * *",
                ConditionsJson = "{}",
                ActionsJson = "[]",
                // Issue #580: on, so it shows on the Scheduled jobs page with Run now; each data set has its own switch, all off
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            }
            ,
            new PlatformAutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Project Time and Leaver Alerts",
                Description = "Tells a project's CJT, its consultant and the SAM Technical and Customer Journey Leads in the app when a consultancy project may run out of time, or its consultant or CJT has left or moved team. Once per change. On until an admin turns it off.",
                TargetApp = "samsync",
                JobKey = ProjectAlerts.JobKey,
                TriggerType = "Schedule",
                ScheduleIntervalMinutes = 1440,
                // Every day at 07:00 UK
                ScheduleCron = "0 7 * * *",
                ConditionsJson = "{}",
                ActionsJson = JsonSerializer.Serialize(new object[]
                {
                    new { type = "notify", label = "Tell the project's CJT and consultant, and the Leads", deepLinkUrl = "/consultancy" }
                }, JsonOptions),
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedByEmail = "system@samsync",
                CreatedAt = now,
                UpdatedAt = now
            }
        };

        if (seeds.All(s => existingSet.Contains(s.JobKey))) return;

        // Issue #27: two replicas starting together would both insert. Take the lock, then look again.
        await using var turn = jobLock is null ? null : await jobLock.AcquireAsync("automation:seed", wait: true, ct);
        existingSet.UnionWith(await db.AutomationRules.Where(r => r.IsBuiltIn).Select(r => r.JobKey).ToListAsync(ct));

        var added = 0;
        foreach (var seed in seeds)
        {
            if (!existingSet.Contains(seed.JobKey))
            {
                db.AutomationRules.Add(seed);
                added++;
            }
        }

        if (added > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded {Count} built-in automation rule(s).", added);
        }
    }
}
