namespace SamSyncOrbit.SharedData;

/// <summary>
/// The kinds of work a person can be assigned or own, by team (issue "JML: team movers"). The one copy of the map:
/// Sync sends each user's kinds to its pickers. No team, or a team not listed here, can do everything, as before, except project tasks and managing a project as its CJT.
/// </summary>
public static class TeamWork
{
    public const string Projects = "projects"; // consultancy projects, and the consultant on a document
    public const string Tasks = "tasks";
    public const string SamSupport = "samSupport";
    public const string IntelAnalyst = "intelAnalyst";
    public const string L3 = "l3";
    public const string CjtContact = "cjtContact";
    public const string Renewals = "renewals";
    public const string Cases = "cases";
    public const string AccountPlans = "accountPlans"; // QBR owners, plan items and savings
    public const string Problems = "problems";
    public const string FollowUps = "followUps";
    public const string ProjectTasks = "projectTasks"; // tasks on a project that needs a SOW: SAM Technical only, no team isn't enough
    public const string ProjectCjt = "projectCjt"; // the CJT who manages a project: Customer Journey only, no team isn't enough

    public static readonly IReadOnlyList<string> All =
        [Projects, Tasks, SamSupport, IntelAnalyst, L3, CjtContact, Renewals, Cases, AccountPlans, Problems, FollowUps, ProjectTasks, ProjectCjt];

    private static readonly string[] Technical = [Projects, Tasks, ProjectTasks, SamSupport, L3, Renewals, Cases, AccountPlans, Problems, FollowUps];
    private static readonly string[] Intelligence = [Tasks, IntelAnalyst, Cases, AccountPlans, Problems, FollowUps];
    private static readonly string[] Journey = [Tasks, CjtContact, Renewals, AccountPlans, FollowUps, ProjectCjt];
    private static readonly string[] Delivery = [Renewals, AccountPlans, FollowUps];
    private static readonly string[] Dex = [Cases, Problems, FollowUps];
    private static readonly string[] FinOps = [AccountPlans, FollowUps];

    private static readonly string[] Unlisted = [.. All.Where(k => k is not (ProjectTasks or ProjectCjt))];

    // Team names are typed. KEEP IN STEP with TeamNames in orbit/src/Orbit.Core/OrbitStore.cs
    private static readonly Dictionary<string, string[]> ByTeam = new()
    {
        ["samtechnical"] = Technical, ["technical"] = Technical,
        ["samintelligence"] = Intelligence, ["intelligence"] = Intelligence,
        ["delivery"] = Delivery, ["samdelivery"] = Delivery,
        ["aternitydex"] = Dex, ["aternity"] = Dex, ["dex"] = Dex,
        ["customerjourney"] = Journey, ["cjt"] = Journey, ["cjtoperations"] = Journey,
        ["finops"] = FinOps,
    };

    /// <summary>Capitals, spaces and the word "team" don't matter.</summary>
    public static string Key(string? team)
        => (team ?? "").ToLowerInvariant().Replace(" ", "").Replace("team", "");

    public static IReadOnlyList<string> KindsFor(string? team) => ByTeam.GetValueOrDefault(Key(team)) ?? Unlisted;

    public static bool Allows(string? team, string kind) => KindsFor(team).Contains(kind);
}
