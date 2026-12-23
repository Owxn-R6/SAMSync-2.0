namespace SamSyncOrbit.SharedData.Automation;

/// <summary>
/// Issue #292: the record an app-event rule fired for, which its record actions (task, note, field, escalate, HOT) work on.
/// Entity is "Case" or "Account"; any other record passes its customer as AccountId.
/// </summary>
public sealed record RuleSubject(string Entity, Guid Id, Guid? AccountId = null);
