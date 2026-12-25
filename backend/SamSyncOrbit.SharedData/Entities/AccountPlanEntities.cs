namespace SamSyncOrbit.SharedData.Entities;

/// <summary>Issue #179 (db/112): one account's QBR cadence and owner. The last QBR is worked out, never stored (see AccountPlans).</summary>
public sealed class SamAccountPlan
{
    public Guid AccountId { get; set; }
    public int? QbrCadenceMonths { get; set; }
    public DateOnly? QbrCadenceSetOn { get; set; }
    public Guid? QbrOwnerUserId { get; set; }
    public DateOnly? QbrRemindedDue { get; set; }
    /// <summary>Issue #554: the due date the "QBR Pack Ready" rule last told the owner about (db/139).</summary>
    public DateOnly? QbrPackSentDue { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>Issue #179: a goal, objective, risk, opportunity or key stakeholder on an account plan.</summary>
public sealed class SamAccountPlanItem
{
    public static readonly string[] Kinds = ["Goal", "Objective", "Risk", "Opportunity", "Stakeholder"];

    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Kind { get; set; } = "Goal";
    public string Title { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public Guid? OwnerUserId { get; set; }
    public DateOnly? ReviewDate { get; set; }
    public Guid? ConsultancyProjectId { get; set; }
    public DateOnly? RemindedDue { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Issue #551 (db/131): a playbook started on an account. Its tasks are consultancy tasks pointing back here
/// (consultancy_tasks.playbook_run_id). Open while ClosedAt is null; one open run per account and playbook.</summary>
public sealed class SamAccountPlaybook
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid PlaybookId { get; set; }
    public string PlaybookName { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? StartedByUserId { get; set; }
    public Guid? StartedByRuleId { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

/// <summary>Issue #550 (db/133): a saving found on an account, potential against realised. Values are finance data.</summary>
public sealed class SamAccountSaving
{
    public static readonly string[] Kinds = ["HardSaving", "CostAvoidance"];
    public static readonly string[] Statuses = ["Identified", "InProgress", "Realised", "Dropped"];

    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Publisher { get; set; }
    public string? Product { get; set; }
    public string Kind { get; set; } = "HardSaving";
    public string Status { get; set; } = "Identified";
    public decimal? PotentialValue { get; set; }
    public decimal? RealisedValue { get; set; }
    public DateOnly? RealisedOn { get; set; }
    public Guid? OwnerUserId { get; set; }
    public string SourceNote { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Issue #552 (db/134): the hours an account bought, HoursPerPeriod every PeriodMonths months counted from PeriodStart.
/// AlertedPeriod is the start of the period the "Contract Hours Running Low" rule last alerted about.</summary>
public sealed class SamContractHours
{
    public Guid AccountId { get; set; }
    public decimal HoursPerPeriod { get; set; }
    public int PeriodMonths { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly? AlertedPeriod { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>Issue #552 (db/134): hours a person spent for an account on a day, optionally on one of its consultancy projects or tasks.</summary>
public sealed class SamTimeEntry
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid UserId { get; set; }
    public DateOnly EntryDate { get; set; }
    public decimal Hours { get; set; }
    public string? Note { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? TaskId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Issue #555 (db/137): a vendor audit of a customer. Sync only, never sent to ServiceNow. The pounds are finance data.</summary>
public sealed class SamVendorAudit
{
    public static readonly string[] Statuses = ["Notified", "DataCollection", "Review", "Negotiation", "Closed"];

    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string Publisher { get; set; } = string.Empty;
    public string? Auditor { get; set; }
    public DateOnly NoticeDate { get; set; }
    public string Scope { get; set; } = string.Empty;
    public string Status { get; set; } = "Notified";
    public decimal? ExposureValue { get; set; }
    public decimal? SettledValue { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>Issue #555 (db/137): a key date of a vendor audit. RemindedFor is set by the reminder rule only.</summary>
public sealed class SamVendorAuditMilestone
{
    public Guid Id { get; set; }
    public Guid AuditId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public DateOnly? DoneOn { get; set; }
    public DateOnly? RemindedFor { get; set; }
}
