using SamSyncOrbit.SharedData.Entities;

namespace SamSyncOrbit.SharedData;

/// <param name="State">"", "OnTrack", "AtRisk" or "Over".</param>
public sealed record ProjectTimeSummary(decimal Budget, decimal Used, decimal Remaining, decimal Forecast, decimal Pace, string State);

/// <summary>One task's planned hours, and the hours it took (null when nothing is entered).</summary>
public sealed record TaskHours(decimal Planned, decimal? Taken, bool Completed);

/// <summary>
/// Issues #781 and #782: how a project is doing for time, and when its people need replacing. The one copy of the rules.
/// KEEP IN STEP: TimeOf and Gone in orbit/src/Orbit.Web/SamSyncCustomers.cs
/// </summary>
public static class ProjectTime
{
    public const decimal MostTaken = 1000;
    public const string TakenFirst = "Enter the time taken before completing this task.";
    public const string PlanIsFixed = "The planned time is fixed once work starts. Enter the time taken instead.";
    public const string TakenRange = "Time taken must be from 0 to 1000 hours.";
    public const string AtRisk = "AtRisk", Over = "Over", OnTrack = "OnTrack";
    public const string HasLeft = "Left", MovedTeam = "Moved team";

    public static bool IsOpen(string status) => status is not ("Completed" or "Cancelled");

    /// <summary>A SOW-led project's budget is what its tasks plan; any other's is its own hours. time_entries are not added: that would count work twice.</summary>
    public static ProjectTimeSummary Summary(bool sowRequired, decimal projectHours, IReadOnlyCollection<TaskHours> tasks)
    {
        var budget = sowRequired ? tasks.Sum(t => t.Planned) : projectHours;
        var measured = tasks.Where(t => t.Completed && t.Planned > 0 && t.Taken is not null).ToList();
        var pace = measured.Count < 2 ? 1m : Math.Clamp(measured.Sum(t => t.Taken!.Value) / measured.Sum(t => t.Planned), 1m, 3m);
        var used = tasks.Sum(t => t.Taken ?? 0);
        var forecast = used + tasks.Sum(t => t.Completed ? t.Taken is null ? t.Planned : 0 : Math.Max(t.Planned * pace - (t.Taken ?? 0), 0));
        var state = budget == 0 || tasks.All(t => t.Taken is null) ? ""
            : used > budget ? Over : forecast > budget * 1.1m ? AtRisk : OnTrack;
        return new(budget, used, budget - used, Math.Round(forecast, 2), Math.Round(pace, 2), state);
    }

    /// <summary>Why the person saved on an open project needs replacing: "", "Left" or "Moved team".</summary>
    /// <param name="left">Inactive or archived. "Can be assigned" alone doesn't count.</param>
    public static string ReplaceReason(bool left, string? team, string kind)
        => left ? HasLeft : TeamWork.Allows(team, kind) ? "" : MovedTeam;

    public static string ReplaceReason(SamConsultancyProject project, SharedUser? person, string kind)
        => project.ArchivedAt is null && IsOpen(project.StatusCode) && person is not null
            ? ReplaceReason(!person.IsActive || person.ArchivedAt is not null, person.TeamName, kind) : "";

    /// <summary>Planned hours of a SOW task can't change once work has started.</summary>
    public static bool PlanFixed(SamConsultancyProject? project, string sowKey) => project?.SowLockedAt is not null && sowKey.Length > 0;

    /// <summary>A task on a project needs its time taken before it becomes Completed. One already Completed still saves.</summary>
    public static void CheckCompleting(bool onProject, string statusBefore, string status, decimal? taken)
    {
        if (onProject && status == SowRules.Completed && statusBefore != SowRules.Completed && taken is null) throw new SowRefusedException(TakenFirst);
    }

    public static decimal? Tidy(decimal? hours) => hours is decimal h ? Math.Round(h, 2) : null;
}
