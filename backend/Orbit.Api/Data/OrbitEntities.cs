namespace Orbit.Api.Data;

// The 5 orbit.* tables not yet mapped in SamSyncOrbit.SharedData/PlatformDbContext.cs (see db/002_init_40_tables.sql).
// Property names map to columns through UseSnakeCaseNamingConvention(); none contain digits (guide 4.2).

/// <summary>orbit.configurations: ORBIT's global settings (replaces config.json), one JSON document per key and stage.</summary>
public sealed class OrbitConfiguration
{
    public Guid Id { get; set; }
    public string ConfigKey { get; set; } = string.Empty;
    public string EnvironmentStage { get; set; } = "Production";
    public bool IsActive { get; set; } = true;
    public string ValueJson { get; set; } = "{}";
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>orbit.engagement_snapshots: one engagement reading per account per day (replaces engagement.json data/history).</summary>
public sealed class OrbitEngagementSnapshot
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public DateOnly SnapshotDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public decimal EngagementScore { get; set; }
    public decimal SetupDepthScore { get; set; }
    public string DataJson { get; set; } = "{}";
    public string CommercialJson { get; set; } = "{}";
    public string HistoryJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>orbit.engagement_plans: the engagement plan and renewal outcomes for an account (replaces engagement.json plan/outcomes).</summary>
public sealed class OrbitEngagementPlan
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid? OwnerUserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Status { get; set; } = "Active";
    public string? GeneratedCaseText { get; set; }
    public string PlanItemsJson { get; set; } = "[]";
    public string OutcomesJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>orbit.campaigns: a targeted push across several accounts.</summary>
public sealed class OrbitCampaign
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CampaignType { get; set; } = string.Empty;
    public string Status { get; set; } = "Active";
    public Guid? OwnerUserId { get; set; }
    public string TargetCriteriaJson { get; set; } = "{}";
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>orbit.campaign_accounts: which accounts are in a campaign.</summary>
public sealed class OrbitCampaignAccount
{
    public Guid CampaignId { get; set; }
    public Guid AccountId { get; set; }
    public string Status { get; set; } = "Targeted";
    public string? Notes { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>orbit.read_snapshots: database-backed ORBIT read-model route payloads.</summary>
public sealed class OrbitReadSnapshot
{
    public string Route { get; set; } = string.Empty;
    public string QueryKey { get; set; } = "_";
    public string PayloadJson { get; set; } = "{}";
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.UtcNow;
    public string Source { get; set; } = "postgres";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
