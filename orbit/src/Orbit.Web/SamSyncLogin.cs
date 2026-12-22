// Signing in with a SAMSync email and password: the same accounts, the same rules and the same signed cookie as SAMSync itself.
// It also brings their role and team from the admin console's Users page. What those let them do in ORBIT is decided in OrbitStore (Follow).
// KEEP IN STEP with SAMSync's repository: SamSync.Api/Auth/SignedCookieAuthHandler.cs and SamSyncOrbit.SharedData/Auth/SessionCookieRules.cs (the cookie), SamSyncOrbit.SharedData/Auth/PasswordHashing.cs (passwords) and AuthController.cs (5 tries, 15 minutes)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Npgsql;

public sealed class SamSyncLogin
{
    public const string Cookie = "samsync_session";
    static readonly TimeSpan Lasts = TimeSpan.FromHours(8), RememberedLasts = TimeSpan.FromDays(30);
    // Checked when the email is unknown, so it takes as long as a real one and nobody can fish for accounts
    const string Nobody = "pbkdf2-sha256$310000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    readonly NpgsqlDataSource data;
    readonly byte[] key;       // signs session cookies only, derived from AUTH_SIGNING_KEY (KEEP IN STEP with SAMSync's TokenKeys)
    readonly byte[] legacy;    // AUTH_SIGNING_KEY itself: cookies from before are accepted while this isn't null
    readonly SemaphoreSlim busy = new SemaphoreSlim(4);   // checking a password is slow on purpose, so only a few at once

    // signingKey: AUTH_SIGNING_KEY, the same one SAMSync has. Anybody who has it can sign in as anybody, so it's kept as an Azure secret
    public SamSyncLogin(NpgsqlDataSource data, string signingKey, bool acceptLegacy = true)
    {
        if (string.IsNullOrWhiteSpace(signingKey) || signingKey.Length < 32) throw new InvalidOperationException("AUTH_SIGNING_KEY must be at least 32 characters");
        this.data = data; byte[] master = Encoding.UTF8.GetBytes(signingKey);
        key = HKDF.DeriveKey(HashAlgorithmName.SHA256, master, 32, info: Encoding.UTF8.GetBytes("samsync:session:v1")); if (acceptLegacy) legacy = master;
    }

    // Who a cookie belongs to, or null. Looked up every time, so turning somebody off in SAMSync turns them off here at once.
    // A cookie with an old session version is refused: signing out, a password change or reset, a new role or turning them off
    // adds one (KEEP IN STEP with SessionVersion in SAMSync). So is one from before their latest password change,
    // and so is one for a temporary password. The cookie has no issue time, so it's worked out from its expiry
    public Visitor Who(string cookie)
    {
        if (string.IsNullOrEmpty(cookie) || cookie.Length > 4000) return null;
        string[] p = cookie.Split('.'); if (p.Length != 2) return null;
        byte[] mark, body;
        try { mark = From64(p[1]); body = From64(p[0]); } catch (FormatException) { return null; }
        byte[] signed = Encoding.UTF8.GetBytes(p[0]);
        if (!CryptographicOperations.FixedTimeEquals(mark, HMACSHA256.HashData(key, signed)) && (legacy == null || !CryptographicOperations.FixedTimeEquals(mark, HMACSHA256.HashData(legacy, signed)))) return null;
        Dictionary<string, object> d; long until; Guid id;
        try { d = Json.Read(Encoding.UTF8.GetString(body)) as Dictionary<string, object>; } catch (Exception) { return null; }
        if (!long.TryParse(Json.Str(d, "ExpiresAtUnix"), NumberStyles.None, CultureInfo.InvariantCulture, out until) || until <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
        // SAMSync's admins can view it as somebody else. ORBIT doesn't allow that: its log would name the wrong person
        if (Json.Str(d, "ImpersonatingUserId") != "" || !Guid.TryParse(Json.Str(d, "UserId"), out id)) return null;
        // 5 seconds of slack: the change is stamped with the database's clock, the cookie with this server's
        // Issue #12: no cookie for a temporary password until it's changed. KEEP IN STEP with SamSync.Api/Auth/MustChangePasswordMiddleware.cs
        long issued = until - (long)(Json.Bool(d, "RememberMe") ? RememberedLasts : Lasts).TotalSeconds + 5;
        int version; int.TryParse(Json.Str(d, "SessionVersion"), NumberStyles.None, CultureInfo.InvariantCulture, out version);   // none means 0
        using (var ask = data.CreateCommand("SELECT u.email::text, u.full_name, u.app_role, u.team_name FROM shared.users u LEFT JOIN shared.local_credentials c ON c.user_id = u.id WHERE u.id = @id AND u.is_active AND u.archived_at IS NULL AND u.session_version = @version AND (c.user_id IS NULL OR (NOT c.must_change_password AND floor(extract(epoch FROM c.password_updated_at)) <= @issued))"))
        {
            ask.Parameters.AddWithValue("id", id); ask.Parameters.AddWithValue("issued", issued); ask.Parameters.AddWithValue("version", version);
            using (var r = ask.ExecuteReader()) return r.Read() ? Person(id, r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? "" : r.GetString(3)) : null;
        }
    }

    static Visitor Person(Guid id, string email, string name, string role, string team) { return new Visitor { Id = "samsync:" + id, Email = email, Name = name, Role = role, Team = team }; }

    // Checks an email and password. Gives back the person and their cookie, or the reason it was refused.
    // A temporary password from the admin console only lets them choose their own: the first try answers code "change",
    // and the page sends the same email and temporary password again with newPass. The new one then works in SAMSync too.
    // The new one must pass PasswordRules (the same rules as SAMSync). KEEP IN STEP with SAMSync's PasswordHashing.HashPassword (the stored form)
    public Visitor SignIn(string email, string pass, out string cookie, out string error, out string code, string newPass = null)
    {
        const string wrong = "That email and password don't match.";
        cookie = null; error = wrong; code = "wrong"; email = (email ?? "").Trim();
        if (email == "" || string.IsNullOrEmpty(pass)) { error = "Type your email and password."; return null; }
        if (email.Length > 200 || pass.Length > 500 || email.Contains('\0')) return null;
        Guid id; string name, hash, role, team; bool locked, change; int session;
        using (var ask = data.CreateCommand("SELECT u.id, u.email::text, u.full_name, c.password_hash, coalesce(c.locked_until > now(), false), c.must_change_password, u.app_role, u.team_name, u.session_version FROM shared.users u JOIN shared.local_credentials c ON c.user_id = u.id WHERE u.email = @email::citext AND u.is_active AND u.archived_at IS NULL"))
        {
            ask.Parameters.AddWithValue("email", email);
            using (var r = ask.ExecuteReader())
            {
                if (!r.Read()) { r.Close(); Matches(Nobody, pass); return null; }
                id = r.GetGuid(0); email = r.GetString(1); name = r.GetString(2); hash = r.GetString(3); locked = r.GetBoolean(4); change = r.GetBoolean(5); role = r.GetString(6); team = r.IsDBNull(7) ? "" : r.GetString(7); session = r.GetInt32(8);
            }
        }
        if (locked) { Log(id, "LoginLocked"); error = "Too many wrong tries. Try again in 15 minutes."; return null; }
        // Counted before checking, in one step, so lots of guesses at the same moment can't slip past the limit
        int tries;
        using (var ask = data.CreateCommand("UPDATE shared.local_credentials SET failed_attempts = failed_attempts + 1, locked_until = CASE WHEN failed_attempts + 1 >= 5 THEN now() + interval '15 minutes' ELSE locked_until END, updated_at = now() WHERE user_id = @id AND (locked_until IS NULL OR locked_until <= now()) RETURNING failed_attempts"))
        {
            ask.Parameters.AddWithValue("id", id); object n = ask.ExecuteScalar();
            if (n == null) { error = "Too many wrong tries. Try again in 15 minutes."; return null; }
            tries = (int)n;
        }
        if (!Matches(hash, pass)) { Log(id, "LoginFailed"); if (tries >= 5) error = "Too many wrong tries. Try again in 15 minutes."; return null; }
        using (var ask = data.CreateCommand("UPDATE shared.local_credentials SET failed_attempts = 0, locked_until = NULL, last_login_at = CASE WHEN @in THEN now() ELSE last_login_at END, updated_at = now() WHERE user_id = @id"))
        {
            ask.Parameters.AddWithValue("id", id); ask.Parameters.AddWithValue("in", !change); ask.ExecuteNonQuery();
        }
        if (change)
        {
            if (string.IsNullOrEmpty(newPass)) { code = "change"; error = null; return null; }
            code = "pass";
            error = PasswordRules.Problem(newPass, name, email); if (error != null) return null;
            if (newPass == pass) { error = "Choose a different password from the temporary one."; return null; }
            using (var ask = data.CreateCommand("UPDATE shared.local_credentials SET password_hash = @hash, must_change_password = false, failed_attempts = 0, locked_until = NULL, last_login_at = now(), password_updated_at = now(), updated_at = now() WHERE user_id = @id AND must_change_password"))
            {
                ask.Parameters.AddWithValue("id", id); ask.Parameters.AddWithValue("hash", Hash(newPass));
                if (ask.ExecuteNonQuery() != 1) { code = "wrong"; error = "That password has just been changed. Sign in again."; return null; }
            }
            session = Revoke(id);
            Log(id, "PasswordChanged");
        }
        Log(id, "LoginSuccess");
        cookie = Bake(id, email, session); error = null;
        return Person(id, email, name, role, team);
    }

    // Signs them out everywhere, so a copied cookie stops working. Gives the version a new cookie must carry
    int Revoke(Guid id)
    {
        using (var ask = data.CreateCommand("UPDATE shared.users SET session_version = session_version + 1 WHERE id = @id RETURNING session_version"))
        { ask.Parameters.AddWithValue("id", id); return (int)ask.ExecuteScalar(); }
    }

    public void SignOut(string cookie)
    {
        var who = Who(cookie);
        if (who != null) Revoke(Guid.Parse(who.Id.Substring("samsync:".Length)));
    }

    string Bake(Guid id, string email, int version)
    {
        string body = To64(Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object> { { "UserId", id.ToString() }, { "Email", email }, { "ExpiresAtUnix", DateTimeOffset.UtcNow.Add(Lasts).ToUnixTimeSeconds() }, { "RememberMe", false }, { "ImpersonatingUserId", null }, { "ImpersonationSessionId", null }, { "SessionVersion", version } })));
        return body + "." + To64(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(body)));
    }

    // Changing your own password from ORBIT's menu, while signed in. The same checks as SAMSync's change-password:
    // the current one must be right (wrong tries count towards the 15-minute lock), and the new one must pass PasswordRules.
    // code: "signin" (not signed in any more), "wrong" (current password), "pass" (the new one), or "locked".
    // The change signs out every older session, this one included, so fresh is a new cookie for this one
    public bool ChangePassword(string cookie, string old, string pass, out string error, out string code, out string fresh)
    {
        error = "You've been signed out. Sign in again."; code = "signin"; fresh = null;
        var who = Who(cookie); Guid id;
        if (who == null || !Guid.TryParse(who.Id.Substring("samsync:".Length), out id)) return false;
        code = "wrong"; error = "Your current password isn't right.";
        if (string.IsNullOrEmpty(old) || old.Length > 500) return false;
        string hash; bool locked;
        using (var ask = data.CreateCommand("SELECT password_hash, coalesce(locked_until > now(), false) FROM shared.local_credentials WHERE user_id = @id"))
        {
            ask.Parameters.AddWithValue("id", id);
            using (var r = ask.ExecuteReader()) { if (!r.Read()) return false; hash = r.GetString(0); locked = r.GetBoolean(1); }
        }
        if (locked) { code = "locked"; error = "Too many wrong tries. Try again in 15 minutes."; return false; }
        if (!Matches(hash, old))
        {
            using (var ask = data.CreateCommand("UPDATE shared.local_credentials SET failed_attempts = failed_attempts + 1, locked_until = CASE WHEN failed_attempts + 1 >= 5 THEN now() + interval '15 minutes' ELSE locked_until END, updated_at = now() WHERE user_id = @id"))
            { ask.Parameters.AddWithValue("id", id); ask.ExecuteNonQuery(); }
            Log(id, "PasswordChangeFailed"); return false;
        }
        code = "pass";
        error = PasswordRules.Problem(pass, who.Name, who.Email); if (error != null) return false;
        if (pass == old) { error = "Choose a different password from your current one."; return false; }
        // Only if it hasn't changed meanwhile (on the other site, say), so two changes at once can't both win
        using (var ask = data.CreateCommand("UPDATE shared.local_credentials SET password_hash = @new, must_change_password = false, failed_attempts = 0, locked_until = NULL, password_updated_at = now(), updated_at = now() WHERE user_id = @id AND password_hash = @old"))
        {
            ask.Parameters.AddWithValue("id", id); ask.Parameters.AddWithValue("new", Hash(pass)); ask.Parameters.AddWithValue("old", hash);
            if (ask.ExecuteNonQuery() != 1) { code = "wrong"; error = "Your password was just changed somewhere else. Try again."; return false; }
        }
        int version = Revoke(id);
        Log(id, "PasswordChanged"); error = null; code = null; fresh = Bake(id, who.Email, version);
        return true;
    }

    // Stored exactly as SAMSync stores it, so either site can check it
    string Hash(string pass)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        busy.Wait();
        try { return "pbkdf2-sha256$310000$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(pass, salt, 310000, HashAlgorithmName.SHA256, 32)); }
        finally { busy.Release(); }
    }

    bool Matches(string stored, string pass)
    {
        string[] p = stored.Split('$'); int rounds;
        if (p.Length != 4 || p[0] != "pbkdf2-sha256" || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out rounds) || rounds < 1 || rounds > 5000000) return false;
        busy.Wait();
        try { byte[] want = Convert.FromBase64String(p[3]); return want.Length >= 16 && CryptographicOperations.FixedTimeEquals(want, Rfc2898DeriveBytes.Pbkdf2(pass, Convert.FromBase64String(p[2]), rounds, HashAlgorithmName.SHA256, want.Length)); }
        catch (FormatException) { return false; }
        finally { busy.Release(); }
    }

    // SAMSync's own record of sign-ins, in its own words, marked as coming from ORBIT
    void Log(Guid id, string what)
    {
        using (var ask = data.CreateCommand("INSERT INTO shared.audit_log (actor_user_id, source_app, action, entity_schema, entity_table, entity_id) VALUES (@id, 'orbit', @what, 'shared', 'users', @id)"))
        {
            ask.Parameters.AddWithValue("id", id); ask.Parameters.AddWithValue("what", what); ask.ExecuteNonQuery();
        }
    }

    static string To64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
    static byte[] From64(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=')); }
}
