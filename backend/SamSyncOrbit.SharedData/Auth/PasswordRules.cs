namespace SamSyncOrbit.SharedData.Auth;

/// <summary>
/// The one set of rules every chosen password must pass, in SAMSync, the admin console and ORBIT.
/// Agreed with Rob on 15 Dec 2026: at least 12 characters, with a capital letter, a small letter,
/// a number and a special character, and not containing the person's name or email.
/// KEEP IN STEP with ORBIT's copy (orbit/src/Orbit.Web/PasswordRules.cs) and the hints shown on
/// SAMSync's sign-in page (frontend/src/auth/passwordRules.ts) and ORBIT's (orbit/web/northstar/pages/sign-in.js).
/// </summary>
public static class PasswordRules
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    /// <summary>Shown under the box where people choose a password.</summary>
    public const string Hint = "At least 12 characters, with a capital letter, a small letter, a number and a special character (like ! ? # or £). Don't use your name or email.";

    /// <summary>
    /// Null if the password is fine, otherwise one sentence saying what's missing.
    /// fullName and email are the person's own, so the password can't contain them.
    /// </summary>
    public static string? Problem(string? password, string? fullName = null, string? email = null)
    {
        password ??= string.Empty;
        if (password.Length > MaxLength) return $"Your password can't be longer than {MaxLength} characters.";

        var missing = new List<string>();
        if (password.Length < MinLength) missing.Add($"at least {MinLength} characters");
        if (!password.Any(char.IsUpper)) missing.Add("a capital letter");
        if (!password.Any(char.IsLower)) missing.Add("a small letter");
        if (!password.Any(char.IsDigit)) missing.Add("a number");
        if (!password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))) missing.Add("a special character (like ! ? # or £)");
        if (missing.Count > 0) return "Your password needs " + JoinList(missing) + ".";

        var lower = password.ToLowerInvariant();
        if (PersonalWords(fullName, email).Any(lower.Contains)) return "Your password can't contain your name or email.";
        return null;
    }

    // Parts of their name, and of their email before the @, that are 3 letters or longer
    static IEnumerable<string> PersonalWords(string? fullName, string? email)
    {
        var local = (email ?? string.Empty).Split('@')[0];
        var words = new List<string> { local };
        words.AddRange((fullName ?? string.Empty).Split(Separators, StringSplitOptions.RemoveEmptyEntries));
        words.AddRange(local.Split(Separators, StringSplitOptions.RemoveEmptyEntries));
        return words.Select(w => w.Trim().ToLowerInvariant()).Where(w => w.Length >= 3).Distinct();
    }

    static readonly char[] Separators = { ' ', '.', '-', '_', '\'', '+' };

    static string JoinList(List<string> items) =>
        items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];
}
