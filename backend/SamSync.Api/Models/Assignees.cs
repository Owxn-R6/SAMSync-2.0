namespace SamSync.Api.Models;

/// <summary>
/// Issue #486: work is assigned to people from the users table, never to a typed name, so a misspelling can't send it to
/// the wrong person or nobody. Only active users who can be assigned to (admin console) are accepted for a new assignment.
/// </summary>
public static class Assignees
{
    /// <summary>
    /// Settles one person field. The client sends the user's id; a client that only sends a name (an import, an older page)
    /// gets the one active, assignable user with that name or email (exact first, then ignoring case and spaces).
    /// What was saved before is kept when sent back unchanged, even a name that matches no user (it stays listed on the
    /// Data quality page) or someone since made unassignable.
    /// On success <paramref name="userId"/> is the user's id, "" for nobody, or null to keep what is stored.
    /// </summary>
    /// <returns>An error for the field, or null.</returns>
    public static string? Resolve(IReadOnlyCollection<AppUser> users, string label, ref string? userId, string? name, string? existingUserId, string? existingName)
    {
        var id = userId?.Trim();
        if (!string.IsNullOrEmpty(id))
        {
            if (id == existingUserId) return null;
            userId = id;
            return users.Any(u => u.Id == id && Assignable(u)) ? null : $"{label} must be someone who can be assigned work.";
        }

        var typed = Tidy(name);
        if (typed.Length == 0)
        {
            userId = string.Empty;
            return null;
        }
        if (existingName is not null && typed == Tidy(existingName))
        {
            userId = string.IsNullOrEmpty(existingUserId) ? null : existingUserId;
            return null;
        }

        var candidates = users.Where(Assignable).ToList();
        var matches = candidates.Where(u => u.FullName == name?.Trim() || string.Equals(u.Email, typed, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches = candidates.Where(u => string.Equals(Tidy(u.FullName), typed, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 1)
        {
            userId = matches[0].Id;
            return null;
        }
        return matches.Count == 0
            ? $"{label}: nobody called \"{typed}\" can be assigned work. Pick someone from the list."
            : $"{label}: more than one person is called \"{typed}\". Pick one from the list.";
    }

    /// <summary>
    /// <see cref="Resolve"/>, then hands the record its settled id and the name to show: the user's full name, "" for nobody,
    /// or the stored name when it is kept.
    /// </summary>
    public static string? Settle(IReadOnlyCollection<AppUser> users, string label, string? userId, string? name,
        string? existingUserId, string? existingName, Action<string?, string> set)
    {
        var id = userId;
        if (Resolve(users, label, ref id, name, existingUserId, existingName) is { } error) return error;
        var shown = id is null ? existingName ?? string.Empty
            : id.Length == 0 ? string.Empty
            : users.FirstOrDefault(u => u.Id == id)?.FullName ?? existingName ?? string.Empty;
        set(id, shown);
        return null;
    }

    public static bool Assignable(AppUser u) => u.IsActive && u.IsAssignable;

    private static string Tidy(string? name) => string.Join(' ', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
