namespace SamSyncOrbit.SharedData.Entities;

/// <summary>Issue #485: one issue that may affect several customers (db/096). Kept in Sync only; never sent to ServiceNow.</summary>
public sealed class SamProblem
{
    public static readonly string[] Statuses = ["Suspected", "Investigating", "Known error", "Resolved"];

    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = "Suspected";
    public Guid? OwnerUserId { get; set; }
    public string? Product { get; set; }
    public string RootCause { get; set; } = string.Empty;
    public string Workaround { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    /// <summary>When it was set to Resolved (db/153); empty while it isn't.</summary>
    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>The embedding of a case's cleaned text (db/153). By case ID only: the text itself is never stored here.</summary>
public sealed class SamCaseVector
{
    public Guid CaseId { get; set; }
    public string Model { get; set; } = string.Empty;
    public string TextHash { get; set; } = string.Empty;
    public float[] Vector { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A customer or vendor case linked to a problem.</summary>
public sealed class SamProblemCase
{
    public Guid ProblemId { get; set; }
    public Guid CaseId { get; set; }
    public DateTimeOffset LinkedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? LinkedByUserId { get; set; }
}

/// <summary>A group of open cases the rules in <see cref="ProblemSuggestions"/> think may be one problem.</summary>
public sealed class SamProblemSuggestion
{
    public Guid Id { get; set; }
    public string Signature { get; set; } = string.Empty;
    public string Rule { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string CaseIdsJson { get; set; } = "[]";
    /// <summary>Open, Accepted or Dismissed.</summary>
    public string Status { get; set; } = "Open";
    public Guid? ProblemId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }
}
