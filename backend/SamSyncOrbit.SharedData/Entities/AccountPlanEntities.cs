namespace SamSyncOrbit.SharedData.Entities;

/// <summary>Issue #179 (db/112): one account's QBR cadence and owner. The last QBR is worked out, never stored (see AccountPlans).</summary>
public sealed class SamAccountPlan
{
    public Guid AccountId { get; set; }
    public int? QbrCadenceMonths { get; set; }
    public DateOnly? QbrCadenceSetOn { get; set; }
    public Guid? QbrOwnerUserId { get; set; }
    public DateOnly? QbrRemindedDue { get; set; }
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
