// The rules every ServiceNow case request follows, whether ORBIT or SAMSync's health check advice asks (issue #434).
// Also compiled into backend/SamSync.Api (linked, not copied), so both apps raise the same way. Build both when you change it.
// The rest of the rules (one request per problem, the connection, names to ServiceNow ids, never sent) are in platform.record_servicenow_case_request, db/070
using System.Linq;
using System.Text.RegularExpressions;

public static class CaseRaising
{
    // KEEP IN STEP: the priorities in openRaise in raise-case.js, and PRIORITIES in SAMSync's adviceCase.ts
    public static readonly string[] Priorities = { "1 - Critical", "2 - High", "3 - Moderate", "4 - Low" };

    // A customer never learns their technical health score (owner decision, 23 Dec 2026). So nothing in a case may mention it, not even the internal notes: one wrong setting in ServiceNow would show those too
    // KEEP IN STEP: HUSH in teams/sam-technical/raise-case.js. Also "tech health", "healthscore", "health_score", "scoring 45" and "45 out of 100"
    static readonly Regex HealthScore = new Regex(@"\btech(nical)?[\s_-]*health\b|\bhealth[\s_.-]*(score|rating)|\bscor(e[sd]?|ing)\b[^\d\n]{0,15}\d|\b\d{1,3}\s*(/|out\s+of)\s*100\b", RegexOptions.IgnoreCase);
    // Invisible characters (soft hyphens, zero-width spaces) are taken out first, so they can't split a word the check looks for
    static readonly Regex Invisible = new Regex(@"\p{Cf}");
    public const string HealthScoreRefused = "Take out their technical health score first. Customers never see it, so it can't go in a case, not even in the internal notes.";

    public static bool MentionsHealthScore(params string[] words) { return words.Any(w => w != null && HealthScore.IsMatch(Invisible.Replace(w, ""))); }

    // What ServiceNow's priority field takes: "2 - High" is 2
    public static string PriorityCode(string priority) { return priority.Substring(0, 1); }
}
