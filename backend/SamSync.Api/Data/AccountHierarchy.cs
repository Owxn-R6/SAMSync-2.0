namespace SamSync.Api.Data;

/// <summary>
/// Issue #556: the rules for an account's parent and a contact's "reports to". Both are a tree: no loops, and for accounts at
/// most <see cref="MaxAccountDepth"/> levels. The account page offers only parents that pass (frontend/src/data/accountHierarchy.ts).
/// </summary>
public static class AccountHierarchy
{
    /// <summary>KEEP IN STEP with MAX_ACCOUNT_DEPTH in frontend/src/data/accountHierarchy.ts.</summary>
    public const int MaxAccountDepth = 5;

    /// <summary>Why <paramref name="parentId"/> can't be the account's parent, or null. <paramref name="parentOf"/> holds every
    /// live (not deleted) account's current parent, "" for none; a deleted account isn't in it, so it can't be picked.</summary>
    public static string? AccountParentError(string id, string parentId, IReadOnlyDictionary<string, string> parentOf)
        => Error(id, parentId, parentOf, MaxAccountDepth) switch
        {
            Problem.Self => "A customer can't be its own parent.",
            Problem.Missing => "Pick a parent customer that exists and hasn't been deleted.",
            Problem.Loop => "That parent is already below this customer, so it would make a loop.",
            Problem.TooDeep => $"A customer group can be at most {MaxAccountDepth} levels deep.",
            _ => null,
        };

    /// <summary>Why <paramref name="managerId"/> can't be who the contact reports to, or null. <paramref name="reportsTo"/> holds the
    /// account's live contacts only, so a contact on another account counts as missing.</summary>
    public static string? ReportsToError(string id, string managerId, IReadOnlyDictionary<string, string> reportsTo)
        => Error(id, managerId, reportsTo, int.MaxValue) switch
        {
            Problem.Self => "A contact can't report to themselves.",
            Problem.Missing => "Pick a contact at the same customer.",
            Problem.Loop => "That contact already reports to this one, so it would make a loop.",
            _ => null,
        };

    private enum Problem { None, Self, Missing, Loop, TooDeep }

    private static Problem Error(string id, string parentId, IReadOnlyDictionary<string, string> parentOf, int maxDepth)
    {
        if (string.IsNullOrEmpty(parentId)) return Problem.None;
        if (parentId == id) return Problem.Self;
        if (!parentOf.ContainsKey(parentId)) return Problem.Missing;
        // Levels from the new parent up to the top, the parent included; the count bound stops a loop already stored
        var above = 0;
        for (var p = parentId; !string.IsNullOrEmpty(p) && above <= parentOf.Count; p = parentOf.GetValueOrDefault(p) ?? string.Empty)
        {
            if (p == id) return Problem.Loop;
            above++;
        }
        if (above > parentOf.Count) return Problem.Loop;   // the parent already sits in a stored loop
        return maxDepth != int.MaxValue && above + Height(id, parentOf) > maxDepth ? Problem.TooDeep : Problem.None;
    }

    /// <summary>Levels from the record down to its deepest descendant, the record included.</summary>
    private static int Height(string id, IReadOnlyDictionary<string, string> parentOf)
    {
        if (string.IsNullOrEmpty(id)) return 1;   // a new record has nothing below it ("" is every top record's parent)
        var seen = new HashSet<string> { id };
        var level = new HashSet<string> { id };
        var height = 0;
        while (level.Count > 0)
        {
            height++;
            level = parentOf.Where(kv => level.Contains(kv.Value) && seen.Add(kv.Key)).Select(kv => kv.Key).ToHashSet();
        }
        return height;
    }
}
