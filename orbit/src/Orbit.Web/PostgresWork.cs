// Keeps ORBIT's saved work in the PostgreSQL database it shares with SAMSync, in a table made for ORBIT: orbit.configurations (db/002 in SAMSync's repository).
// It's one row holding the same information as the file on a PC. It needs no change to the database.
// The log goes in shared.audit_log instead, marked orbit, so the admin console shows it next to SAMSync's
// Customers added here, their account manager, Intelligence and CJT contacts and aligned consultant also go in SAMSync's tables (issue #24, db/056), so they're
// entered once for both. Cases already come from shared.cases
// ORBIT's health scores are kept by account in orbit.account_metrics_daily (db/060), so a rename in SAMSync keeps them. The blob's copy is left as it was, the way back
using System;
using System.Collections.Generic;
using System.Linq;
using Npgsql;
using NpgsqlTypes;

public sealed class PostgresWork : ISavedWork, IOwnedTables
{
    const string Key = "orbit.workspace", Here = "config_key = '" + Key + "' AND environment_stage = 'Production'";
    readonly NpgsqlDataSource data;
    // Goes up with every save. A save only works if the number in the database is still the one this copy last saw, so two copies can't undo each other
    long seen;

    public bool KeepsLog { get { return true; } }
    public PostgresWork(NpgsqlDataSource data) { this.data = data; }

    public List<string> Read()
    {
        using (var ask = data.CreateCommand("SELECT (value_json->>'save')::bigint, (value_json->'work')::text FROM orbit.configurations WHERE " + Here))
        using (var r = ask.ExecuteReader())
        {
            if (!r.Read()) { seen = 0; return new List<string>(); }
            seen = r.IsDBNull(0) ? -1 : r.GetInt64(0);
            return new List<string> { r.IsDBNull(1) ? "" : r.GetString(1) };   // a row that isn't ours reads as damaged, and is left alone
        }
    }

    public void Write(string json, IList<Done> done = null)
    {
        string sql = seen == 0
            ? "INSERT INTO orbit.configurations (config_key, environment_stage, value_json) VALUES ('" + Key + "', 'Production', jsonb_build_object('save', @next, 'work', @work)) ON CONFLICT (config_key, environment_stage) DO NOTHING"
            : "UPDATE orbit.configurations SET value_json = jsonb_build_object('save', @next, 'work', @work), updated_at = now() WHERE " + Here + " AND (value_json->>'save')::bigint = @seen";
        // The work and its log lines are saved together or not at all, so nothing can change without being in the log
        using (var db = data.OpenConnection())
        using (var both = db.BeginTransaction())
        {
            using (var ask = new NpgsqlCommand(sql, db, both))
            {
                ask.Parameters.AddWithValue("next", seen + 1); ask.Parameters.AddWithValue("work", NpgsqlDbType.Jsonb, json);
                if (seen != 0) ask.Parameters.AddWithValue("seen", seen);
                if (ask.ExecuteNonQuery() != 1) throw new SavedElsewhere();
            }
            foreach (var d in done ?? new Done[0]) { if (d.Action != null) Log(db, both, d); if (d.Score != null) Keep(db, both, d.Score); if (d.Own != null) Own(db, both, d); if (d.NewsSeen != null) Seen(db, both, d); if (d.Paper != null) File(db, both, d); if (d.Shared != null) Share(db, both, d); }
            both.Commit(); seen++;
        }
    }

    // Each account's scores under its current name, for the pages: a year and a bit, as Trend keeps
    const string Owned = "SELECT a.name, to_char(m.metric_date, 'YYYY-MM-DD'), round(m.tech_health_score)::int, m.health_json::text FROM orbit.account_metrics_daily m"
        + " JOIN shared.accounts a ON a.id = m.account_id WHERE a.archived_at IS NULL AND m.source_platform IN ('SnowAtlas', 'SnowSLM') AND m.metric_date > (now() AT TIME ZONE 'Europe/London')::date - 400"
        + " AND (m.tech_health_score IS NOT NULL OR m.health_json IS NOT NULL) ORDER BY m.metric_date, COALESCE(m.health_json ->> 'checkedAt', ''), m.source_platform";
    public Dictionary<string, object> ReadOwned()
    {
        try { return ReadAllOwned(); }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { return null; }   // db/060 hasn't run: the saved work is used as before
    }
    Dictionary<string, object> ReadAllOwned()
    {
        var health = new Dictionary<string, object>(); var history = new Dictionary<string, object>();
        using (var ask = data.CreateCommand(Owned))
        using (var r = ask.ExecuteReader())
            while (r.Read())
            {
                string name = r.GetString(0).Trim(); object days;
                var h = r.IsDBNull(3) ? null : StoredReadings.Parse(r.GetString(3)); if (h != null) health[name] = h;
                if (!r.IsDBNull(2))
                {
                    if (!history.TryGetValue(name, out days)) history[name] = days = new List<object>();
                    var list = (List<object>)days; var day = new Dictionary<string, object> { { "d", r.GetString(1) }, { "s", r.GetInt32(2) } };
                    if (h != null) OrbitStore.Reasons(day, list.LastOrDefault() as Dictionary<string, object>, h);   // what moved it, from the day's own saved health (#546)
                    list.Add(day);
                }
            }
        foreach (List<object> list in history.Values) TechHealth.SamePoints(list.Cast<Dictionary<string, object>>().ToList());   // days from before the points changed
        var rules = new Dictionary<string, object>(); var logos = new Dictionary<string, object>(); var service = new Dictionary<string, object>();
        using (var ask = data.CreateCommand(Settings))
        using (var r = ask.ExecuteReader())
            while (r.Read())
            {
                string name = r.GetString(0).Trim(); var rule = new Dictionary<string, object>();
                if (!r.IsDBNull(1)) rule["target"] = r.GetInt32(1);
                if (!r.IsDBNull(2)) rule["days"] = r.GetInt32(2);
                if (rule.Count > 0) rules[name] = rule;
                if (!r.IsDBNull(3)) logos[name] = r.GetString(3);
            }
        using (var ask = data.CreateCommand(Months))
        using (var r = ask.ExecuteReader())
            while (r.Read()) { var v = StoredReadings.Parse(r.GetString(1)); if (v != null) service[r.GetString(0).Trim()] = v; }
        var all = new Dictionary<string, object> { { "health", health }, { "history", history }, { "rules", rules }, { "logos", logos }, { "service", service } };
        // Each of these only when it can be read: otherwise the saved work's copy stays in use
        var packs = new Dictionary<string, object>(); Dictionary<string, object> looks = null; var news = new Dictionary<string, object>();
        if (Each(Packs, r => { var p = StoredReadings.Parse(r.GetString(1)); object l; if (p == null) return; if (!packs.TryGetValue(r.GetString(0).Trim(), out l)) packs[r.GetString(0).Trim()] = l = new List<object>(); ((List<object>)l).Add(p); })) all["packs"] = packs;
        if (Each(Looks, r => looks = StoredReadings.Parse(r.GetString(0))) && looks != null) all["looks"] = looks;   // no row until the colours are first saved after this
        if (Each(News, r => news[r.GetString(0)] = r.GetString(1))) all["news"] = news;
        return all;
    }

    // Each review pack's latest version, newest first, as SavePack filed it (FilePaper)
    const string Packs = "SELECT a.name, s.data_snapshot_json::text FROM (SELECT DISTINCT ON (account_id, document_id) account_id, data_snapshot_json, created_at FROM shared.document_snapshots"
        + " WHERE source_app = 'orbit' AND account_id IS NOT NULL ORDER BY account_id, document_id, version_number DESC) s JOIN shared.accounts a ON a.id = s.account_id WHERE a.archived_at IS NULL ORDER BY s.created_at DESC";
    const string Looks = "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.team_looks' AND environment_stage = 'Production'";
    const string News = "SELECT 'samsync:' || user_id::text, dashboard_prefs_json ->> 'orbitNewsSeen' FROM shared.user_preferences WHERE dashboard_prefs_json ->> 'orbitNewsSeen' IS NOT NULL";
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file")]
    bool Each(string sql, Action<NpgsqlDataReader> row)
    {
        try
        {
            using (var ask = data.CreateCommand(sql))
            using (var r = ask.ExecuteReader())
                while (r.Read()) row(r);
            return true;
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { return false; }
    }

    const string Settings = "SELECT a.name, s.target_pct, s.reporting_days, s.logo_png FROM orbit.account_settings s JOIN shared.accounts a ON a.id = s.account_id WHERE a.archived_at IS NULL";
    // SAM Intelligence's latest month per customer, which is the one the pages work on
    const string Months = "SELECT DISTINCT ON (i.account_id) a.name, i.record::text FROM orbit.intel_service i JOIN shared.accounts a ON a.id = i.account_id"
        + " WHERE a.archived_at IS NULL ORDER BY i.account_id, i.month DESC";

    // A customer's target, window, logo or SAM Intelligence month, on their account. Like Share, the customer has to be exactly one SAMSync account, or nothing is saved
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file; values go in as parameters")]
    static void Own(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        var o = d.Own; string customer = d.Customer ?? ""; object who = Person(d);
        if (o.Store == "looks")
        {
            using (var ask = new NpgsqlCommand("INSERT INTO orbit.configurations (config_key, environment_stage, value_json, updated_by_user_id) VALUES ('orbit.team_looks', 'Production', @v, @who)"
                + " ON CONFLICT (config_key, environment_stage) DO UPDATE SET value_json = EXCLUDED.value_json, updated_at = now(), updated_by_user_id = EXCLUDED.updated_by_user_id", db, both))
            {
                ask.Parameters.AddWithValue("v", NpgsqlDbType.Jsonb, o.Value); ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who);
                ask.ExecuteNonQuery();
            }
            return;
        }
        Guid account = One(db, both, "SELECT id FROM shared.accounts WHERE name = @n AND archived_at IS NULL", customer,
            "Sync has no customer called " + customer + ", so nothing was saved.", "Sync has more than one customer called " + customer + ", so nothing was saved. Ask an admin to sort that out in Sync.");
        var v = o.Value == null ? null : Json.Read(o.Value);
        Action<string, object[]> run = (sql, pairs) =>
        {
            using (var ask = new NpgsqlCommand(sql, db, both))
            {
                ask.Parameters.AddWithValue("a", account); ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who);
                for (int i = 0; i < pairs.Length; i += 2) ask.Parameters.AddWithValue((string)pairs[i], pairs[i + 1] ?? DBNull.Value);
                ask.ExecuteNonQuery();
            }
        };
        const string Upsert = "INSERT INTO orbit.account_settings (account_id, updated_by_user_id) VALUES (@a, @who) ON CONFLICT (account_id) DO NOTHING";
        if (o.Store == "rules")
        {
            var rule = v as Dictionary<string, object>;
            run(Upsert, new object[0]);
            run("UPDATE orbit.account_settings SET target_pct = @t::int, reporting_days = @d::int, updated_at = now(), updated_by_user_id = @who WHERE account_id = @a",
                new object[] { "t", Json.Int(rule, "target"), "d", Json.Int(rule, "days") });
            // What SAMSync shows (orbit.account_indicators) is the latest reading, now scored against the new target
            if (o.Health != null)
                run("UPDATE orbit.account_metrics_daily SET health_json = @h::jsonb WHERE id = (SELECT id FROM orbit.account_metrics_daily WHERE account_id = @a AND source_platform IN ('SnowAtlas', 'SnowSLM')"
                    + " AND health_json IS NOT NULL ORDER BY metric_date DESC, COALESCE(health_json ->> 'checkedAt', '') DESC LIMIT 1)", new object[] { "h", o.Health });
        }
        else if (o.Store == "logos")
        {
            run(Upsert, new object[0]);
            run("UPDATE orbit.account_settings SET logo_png = NULLIF(@l::text, ''), updated_at = now(), updated_by_user_id = @who WHERE account_id = @a", new object[] { "l", v as string });
        }
        else if (o.Store == "service")
        {
            if (v == null) run("DELETE FROM orbit.intel_service WHERE account_id = @a", new object[0]);
            else run("INSERT INTO orbit.intel_service (account_id, month, record, updated_by_user_id) VALUES (@a, @m, @r::jsonb, @who) ON CONFLICT (account_id, month)"
                + " DO UPDATE SET record = EXCLUDED.record, updated_at = now(), updated_by_user_id = EXCLUDED.updated_by_user_id", new object[] { "m", Json.Str((Dictionary<string, object>)v, "m"), "r", o.Value });
        }
    }

    // What's New: the newest update a SAMSync person has seen, with their SAMSync preferences. Never goes backwards
    static void Seen(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        object who = Person(d); if (!(who is Guid)) return;
        using (var ask = new NpgsqlCommand("INSERT INTO shared.user_preferences (user_id, dashboard_prefs_json) VALUES (@who, jsonb_build_object('orbitNewsSeen', @s::text))"
            + " ON CONFLICT (user_id) DO UPDATE SET dashboard_prefs_json = shared.user_preferences.dashboard_prefs_json || jsonb_build_object('orbitNewsSeen', @s::text), updated_at = now()"
            + " WHERE COALESCE(shared.user_preferences.dashboard_prefs_json ->> 'orbitNewsSeen', '') < @s::text", db, both))
        {
            ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who); ask.Parameters.AddWithValue("s", d.NewsSeen);
            ask.ExecuteNonQuery();
        }
    }

    // A new reading on the day's row, which the connector pipeline may have made already with the device counts. A day's score is only ever replaced by another
    static void Keep(NpgsqlConnection db, NpgsqlTransaction both, Score s)
    {
        using (var ask = new NpgsqlCommand("INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform, tech_health_score, health_json) VALUES (@a, @d, @p, @s, @h)"
            + " ON CONFLICT (account_id, metric_date, source_platform) DO UPDATE SET tech_health_score = COALESCE(EXCLUDED.tech_health_score, orbit.account_metrics_daily.tech_health_score), health_json = EXCLUDED.health_json", db, both))
        {
            ask.Parameters.AddWithValue("a", s.Account); ask.Parameters.AddWithValue("d", NpgsqlDbType.Date, s.Day.Date);
            ask.Parameters.AddWithValue("p", string.IsNullOrWhiteSpace(s.SourcePlatform) ? "SnowAtlas" : s.SourcePlatform);
            ask.Parameters.AddWithValue("s", NpgsqlDbType.Numeric, s.Value.HasValue ? (object)(decimal)s.Value.Value : DBNull.Value); ask.Parameters.AddWithValue("h", NpgsqlDbType.Jsonb, s.Health);
            ask.ExecuteNonQuery();
        }
    }

    // Only somebody from SAMSync's list of people can be linked to
    static object Person(Done d) { Guid id; return Guid.TryParse((d.Who ?? "").StartsWith("samsync:", StringComparison.Ordinal) ? d.Who.Substring(8) : "", out id) ? (object)id : DBNull.Value; }

    // Files a finished document in shared.document_snapshots (db/013), linked to its customer, where SAMSync's document pages can find it. Only when exactly one
    // customer there has that name. CAREFUL: if it can't be filed, everything else still saves. That's what the savepoint is for: without it one failure undoes the lot
    const string FilePaper = "INSERT INTO shared.document_snapshots (source_app, document_id, account_id, version_number, title, status, is_frozen, data_snapshot_json, rendered_html, rendered_html_sha256, created_by_user_id)"
        + " SELECT 'orbit', @id, a.id, @version, @title, 'Final', true, @data, @html, @sha, @who FROM shared.accounts a WHERE a.name = @customer AND a.archived_at IS NULL"
        + " AND (SELECT count(*) FROM shared.accounts b WHERE b.name = @customer AND b.archived_at IS NULL) = 1";
    static void File(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        both.Save("paper");
        try
        {
            using (var ask = new NpgsqlCommand(FilePaper, db, both))
            {
                var p = d.Paper; string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(p.Html))).ToLowerInvariant();
                ask.Parameters.AddWithValue("id", p.Id); ask.Parameters.AddWithValue("version", p.Version); ask.Parameters.AddWithValue("title", p.Title); ask.Parameters.AddWithValue("data", NpgsqlDbType.Jsonb, p.Data);
                ask.Parameters.AddWithValue("html", p.Html); ask.Parameters.AddWithValue("sha", sha); ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, Person(d)); ask.Parameters.AddWithValue("customer", d.Customer ?? "");
                p.Filed = ask.ExecuteNonQuery() == 1;
            }
            both.Release("paper");
        }
        catch (PostgresException) { d.Paper.Filed = false; both.Rollback("paper"); }
        if (d.Paper.Kind != null) Note(db, both, d);
    }

    // Issue #533: one short entry in the customer's Sync activity log per document (db/117). A new version updates it, unless someone in Sync deleted it.
    // Like the paper, the same one customer, and a failure here never stops the save. Who and when are the save's own
    const string NotePaper = "INSERT INTO samsync.account_activities (account_id, activity_type, activity_date, summary, outcome, created_by_user_id, updated_by_user_id, source_app, source_ref)"
        + " SELECT a.id, @kind, (now() AT TIME ZONE 'Europe/London')::date, @summary, @points, @who, @who, 'orbit', @id FROM shared.accounts a WHERE a.name = @customer AND a.archived_at IS NULL"
        + " AND (SELECT count(*) FROM shared.accounts b WHERE b.name = @customer AND b.archived_at IS NULL) = 1"
        + " ON CONFLICT (source_app, source_ref) DO UPDATE SET activity_type = @kind, summary = @summary, outcome = @points, updated_at = now(), updated_by_user_id = @who"
        + " WHERE samsync.account_activities.archived_at IS NULL";
    static void Note(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        both.Save("note");
        try
        {
            using (var ask = new NpgsqlCommand(NotePaper, db, both))
            {
                var p = d.Paper;
                ask.Parameters.AddWithValue("id", p.Id); ask.Parameters.AddWithValue("kind", p.Kind); ask.Parameters.AddWithValue("summary", p.Summary ?? ""); ask.Parameters.AddWithValue("points", p.Points ?? "");
                ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, Person(d)); ask.Parameters.AddWithValue("customer", d.Customer ?? "");
                ask.ExecuteNonQuery();
            }
            both.Release("note");
        }
        catch (PostgresException) { both.Rollback("note"); }
    }

    // What SAMSync shows too (issue #24), in the same transaction as the work and its log line. Unlike a paper, a failure here stops the whole save:
    // otherwise ORBIT would show one thing and SAMSync another. A name has to be exactly one customer or person, or the save is refused saying which
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file; names go in as parameters")]
    static void Share(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        var s = d.Shared; string customer = d.Customer ?? ""; object who = Person(d);
        // A missing value goes as an untyped null, which is why the SQL casts each one that can be missing
        Func<string, object[], int> run = (sql, pairs) =>
        {
            using (var ask = new NpgsqlCommand(sql, db, both))
            {
                for (int i = 0; i < pairs.Length; i += 2) ask.Parameters.AddWithValue((string)pairs[i], pairs[i + 1] ?? DBNull.Value);
                ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who);
                return ask.ExecuteNonQuery();
            }
        };
        if (s.Add)
            run("INSERT INTO shared.accounts (name, servicenow_account_id, created_by_user_id, updated_by_user_id) SELECT @c, @sn::text, @who, @who"
                + " WHERE NOT EXISTS (SELECT 1 FROM shared.accounts WHERE name = @c AND archived_at IS NULL)", new object[] { "c", customer, "sn", s.Sn });
        Guid account = One(db, both, "SELECT id FROM shared.accounts WHERE name = @n AND archived_at IS NULL", customer,
            "Sync has no customer called " + customer + ", so nothing was saved.", "Sync has more than one customer called " + customer + ", so nothing was saved. Ask an admin to sort that out in Sync.");
        Func<string, string, Guid> person = (sql, name) => One(db, both, sql, name, "Sync has nobody called " + name + ", so nothing was saved.", "Sync has more than one " + name + ", so nothing was saved.");
        const string Active = "SELECT id FROM shared.users WHERE full_name = @n AND is_active AND archived_at IS NULL";
        // Issue #486: someone Sync lets work be given to. KEEP IN STEP with SamSyncCustomers.Analysts
        const string Assignable = "SELECT id FROM shared.users u WHERE full_name = @n AND is_active AND archived_at IS NULL AND COALESCE((to_jsonb(u) ->> 'can_be_assigned')::boolean, true)";
        // The team map, as on Sync's pages (TeamWork.cs, KEEP IN STEP): a new analyst is SAM Intelligence's, a CJT contact Customer Journey's, a consultant SAM Technical's,
        // or somebody with no team, and only one Sync lets work be given to. Whoever the record already has can be saved again
        Func<Guid, string, string, string, Guid> fits = (id, home, saved, name) =>
        {
            using (var ask = new NpgsqlCommand("SELECT team_name, COALESCE((to_jsonb(u) ->> 'can_be_assigned')::boolean, true) FROM shared.users u WHERE id = @u AND NOT EXISTS (" + saved + ")", db, both))
            {
                ask.Parameters.AddWithValue("u", id); ask.Parameters.AddWithValue("a", account);
                using (var r = ask.ExecuteReader()) if (r.Read())
                {
                    if (!r.GetBoolean(1)) throw new NotShared("Sync doesn't let work be given to " + name + ", so nothing was saved.");
                    string team = r.IsDBNull(0) ? null : r.GetString(0), theirs = OrbitStore.TeamOf(team);
                    if (theirs != "" && theirs != home) throw new NotShared(name + "'s team (" + team + ") doesn't do that work, so nothing was saved.");
                }
            }
            return id;
        };
        // Marked as set by hand, so the ServiceNow sync leaves it alone from now on (owner decision, 22 Dec). "" clears it
        if (s.Am != null)
            run("UPDATE shared.accounts SET account_manager = NULLIF(@am, ''), account_manager_set_locally_at = now(), updated_at = now(), updated_by_user_id = @who WHERE id = @a", new object[] { "am", s.Am, "a", account });
        if (s.Managed != null || s.Intel != null || s.Cjt != null)
        {
            // The Intelligence contact is a Sync user who can be assigned work, as on Sync's account page (issue #486), which then drops any name from the old list
            object intel = s.Intel == null ? null : (object)fits(person(Assignable, s.Intel), "intel", "SELECT 1 FROM samsync.account_profiles p LEFT JOIN samsync.lookup_catalog l ON l.id = p.intel_analyst_lookup_id WHERE p.account_id = @a AND (p.intel_analyst_user_id = u.id OR l.display_name = u.full_name)", s.Intel);
            object cjt = string.IsNullOrEmpty(s.Cjt) ? null : (object)fits(person(Active, s.Cjt), "cjt", "SELECT 1 FROM samsync.account_profiles p WHERE p.account_id = @a AND p.cjt_contact_user_id = u.id", s.Cjt);
            run("INSERT INTO samsync.account_profiles (account_id, created_by_user_id, updated_by_user_id) VALUES (@a, @who, @who) ON CONFLICT (account_id) DO NOTHING", new object[] { "a", account });
            run("UPDATE samsync.account_profiles SET is_managed_service = COALESCE(@managed::boolean, is_managed_service),"
                + " intel_analyst_user_id = COALESCE(@intel::uuid, intel_analyst_user_id), intel_analyst_lookup_id = CASE WHEN @intel::uuid IS NULL THEN intel_analyst_lookup_id END,"
                + " cjt_contact_user_id = CASE WHEN @clearCjt THEN NULL ELSE COALESCE(@cjt::uuid, cjt_contact_user_id) END, updated_at = now(), updated_by_user_id = @who WHERE account_id = @a",
                new object[] { "a", account, "managed", s.Managed, "intel", intel, "cjt", cjt, "clearCjt", s.Cjt == "" });
        }
        if (s.Plats != null) Platforms(db, both, account, who, s.Plats, customer);
        // The project ORBIT shows the consultant of. None open in SAMSync: it stays ORBIT's alone. KEEP IN STEP with db/056 and ssProject in services-and-people.js
        if (s.Align != null)
            run("UPDATE samsync.consultancy_projects SET consultant_user_id = @u, updated_at = now(), updated_by_user_id = @who WHERE id = (SELECT id FROM samsync.consultancy_projects"
                + " WHERE account_id = @a AND archived_at IS NULL AND lower(status_code) NOT IN ('completed', 'closed', 'cancelled', 'canceled', 'signed off')"
                + " ORDER BY consultant_user_id IS NOT NULL DESC, created_at DESC LIMIT 1)", new object[] { "a", account, "u", fits(person(Active, s.Align), "tech", "SELECT 1 FROM samsync.consultancy_projects p WHERE p.account_id = @a AND p.consultant_user_id = u.id AND p.archived_at IS NULL", s.Align) });
    }

    // A customer's platforms, in SAMSync's list (db/161, the main one in their profile) and as their products (owner decision H(b)), the way the feed reads them back
    // (SamSyncCustomers.Platform). A platform they don't have is listed and gets SAMSync's product for it, the first by name; one they no longer have is taken off both.
    // One that comes from an ID SAMSync keeps, or is connected in the admin console, can't be taken off here
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file; values go in as parameters")]
    static void Platforms(NpgsqlConnection db, NpgsqlTransaction both, Guid account, object who, List<string> want, string customer)
    {
        Func<string, Action<NpgsqlCommand>, List<object[]>> rows = (sql, with) =>
        {
            var all = new List<object[]>();
            using (var ask = new NpgsqlCommand(sql, db, both))
            {
                ask.Parameters.AddWithValue("a", account); ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who); if (with != null) with(ask);
                using (var r = ask.ExecuteReader()) while (r.Read()) { var row = new object[r.FieldCount]; r.GetValues(row); all.Add(row); }
            }
            return all;
        };
        want = want.Select(x => SamSyncCustomers.Platform(x) ?? throw new NotShared("Sync has no platform called " + x + ", so nothing was saved.")).Distinct().ToList();
        // False before db/165: only the products are saved then
        var lists = (bool)rows("SELECT COALESCE(has_table_privilege(to_regclass('samsync.account_platforms'), 'DELETE'), false)", null)[0][0];
        var listed = !lists ? new List<(string Name, string Location, bool Main)>()
            : rows("SELECT platform, location, is_main FROM samsync.account_platforms WHERE account_id = @a ORDER BY is_main DESC, created_at, platform", null)
                .Select(r => (Name: (string)r[0], Location: r[1] as string, Main: (bool)r[2])).ToList();
        var have = rows("SELECT ap.id, p.product_name FROM shared.account_products ap JOIN shared.products p ON p.id = ap.product_id WHERE ap.account_id = @a AND ap.archived_at IS NULL", null)
            .Select(r => new { Id = (Guid)r[0], Plat = SamSyncCustomers.Platform((string)r[1]) }).Where(x => x.Plat != null).ToList();
        var fromIds = rows("SELECT identifier_type FROM shared.account_identifiers WHERE account_id = @a AND archived_at IS NULL AND mapping_status <> 'Ignored'", null)
            .Select(r => SamSyncCustomers.Platform(r[0] as string)).Where(x => x != null).ToList();
        var stuck = fromIds.Where(x => !want.Contains(x)).Distinct().ToList();
        if (stuck.Count > 0) throw new NotShared(customer + "'s " + string.Join(" and ", stuck) + " comes from an ID kept in Sync, so nothing was saved. Change it on their customer page there.");
        // Without leave to read the connections, the feed doesn't count them either (Maybe in SamSyncCustomers.cs)
        var connected = !(bool)rows("SELECT COALESCE(has_table_privilege(to_regclass('shared.platform_connections'), 'SELECT'), false)", null)[0][0] ? new List<string>()
            : rows("SELECT platform_type FROM shared.platform_connections WHERE account_id = @a AND archived_at IS NULL", null).Select(r => SamSyncCustomers.Platform(r[0] as string)).Where(x => x != null).ToList();
        var joined = connected.Where(x => !want.Contains(x)).Distinct().ToList();
        if (joined.Count > 0) throw new NotShared(customer + "'s " + string.Join(" and ", joined) + (joined.Count == 1 ? " is" : " are") + " connected in the admin console, so nothing was saved. Remove the connection there first.");
        foreach (var x in have.Where(x => !want.Contains(x.Plat)))
            rows("UPDATE shared.account_products SET archived_at = now(), updated_at = now(), updated_by_user_id = @who WHERE id = @id", c => c.Parameters.AddWithValue("id", x.Id));
        var products = rows("SELECT id, product_name FROM shared.products WHERE archived_at IS NULL AND NOT is_connector ORDER BY product_name", null);
        foreach (var plat in want.Where(p => !have.Any(x => x.Plat == p) && !listed.Any(x => SamSyncCustomers.Platform(x.Name) == p) && !fromIds.Contains(p) && !connected.Contains(p)))
        {
            var product = products.FirstOrDefault(r => SamSyncCustomers.Platform((string)r[1]) == plat);
            if (product != null) rows("INSERT INTO shared.account_products (account_id, product_id, created_by_user_id, updated_by_user_id) VALUES (@a, @p, @who, @who)", c => c.Parameters.AddWithValue("p", (Guid)product[0]));
            else if (!lists || !SamSyncCustomers.InSync.ContainsKey(plat)) throw new NotShared("Sync has no product for " + plat + ", so nothing was saved.");
        }
        if (!lists) return;

        var kept = new List<(string Name, string Location, bool Main)>();
        foreach (var x in listed)
        {
            var plat = SamSyncCustomers.Platform(x.Name);
            if (plat == null || want.Contains(plat)) kept.Add(x);
            else rows("DELETE FROM samsync.account_platforms WHERE account_id = @a AND platform = @p", c => c.Parameters.AddWithValue("p", x.Name));
        }
        foreach (var plat in want.Where(p => SamSyncCustomers.InSync.ContainsKey(p) && !kept.Any(x => SamSyncCustomers.Platform(x.Name) == p)))
        {
            var name = SamSyncCustomers.InSync[plat];
            rows("INSERT INTO samsync.account_platforms (account_id, platform) VALUES (@a, @p)", c => c.Parameters.AddWithValue("p", name));
            kept.Add((name, null, false));
        }
        // Exactly one main while they have any: it stays unless it was taken off
        if (kept.Any(x => x.Main) || (kept.Count == 0 && !listed.Any(x => x.Main))) return;
        var main = kept.FirstOrDefault();
        rows("INSERT INTO samsync.account_profiles (account_id, created_by_user_id, updated_by_user_id) VALUES (@a, @who, @who) ON CONFLICT (account_id) DO NOTHING", null);
        rows("UPDATE samsync.account_profiles SET platform_lookup_id = (SELECT id FROM samsync.lookup_catalog WHERE category = 'Platform' AND display_name = @p LIMIT 1),"
            + " platform_location_lookup_id = (SELECT id FROM samsync.lookup_catalog WHERE category = 'PlatformLocation' AND display_name = @l LIMIT 1), updated_at = now(), updated_by_user_id = @who WHERE account_id = @a",
            c => { c.Parameters.AddWithValue("p", NpgsqlDbType.Text, (object)main.Name ?? DBNull.Value); c.Parameters.AddWithValue("l", NpgsqlDbType.Text, (object)main.Location ?? DBNull.Value); });
    }

    // The one row a name finds, or NotShared saying there were none or several
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file; names go in as parameters")]
    static Guid One(NpgsqlConnection db, NpgsqlTransaction both, string sql, string name, string none, string several)
    {
        var found = new List<Guid>();
        using (var ask = new NpgsqlCommand(sql + " LIMIT 2", db, both))
        {
            ask.Parameters.AddWithValue("n", name);
            using (var r = ask.ExecuteReader()) while (r.Read()) found.Add(r.GetGuid(0));
        }
        if (found.Count != 1) throw new NotShared(found.Count == 0 ? none : several);
        return found[0];
    }

    static void Log(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        // Anybody SAMSync doesn't know is named in the details
        object who = Person(d); bool known = who is Guid;
        var more = new Dictionary<string, object> { { "what", d.What } };
        if (!string.IsNullOrEmpty(d.Customer)) more["customer"] = d.Customer;
        if (!known) more["by"] = d.Name;
        using (var ask = new NpgsqlCommand("INSERT INTO shared.audit_log (actor_user_id, source_app, action, entity_schema, entity_table, diff_json) VALUES (@who, 'orbit', @action, 'orbit', 'configurations', @more)", db, both))
        {
            ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who); ask.Parameters.AddWithValue("action", d.Action); ask.Parameters.AddWithValue("more", NpgsqlDbType.Jsonb, Json.Write(more));
            ask.ExecuteNonQuery();
        }
    }

    // Opens the database. Away from this PC the connection is always encrypted, whatever the setting says
    public static NpgsqlDataSource Open(string connection)
    {
        var b = new NpgsqlConnectionStringBuilder(connection) { ApplicationName = "orbit", Timeout = 15, CommandTimeout = 20, MaxPoolSize = 5, ConnectionIdleLifetime = 60, IncludeErrorDetail = false };   // the server has 50 connections for every app
        if (b.Host != "localhost" && b.Host != "127.0.0.1" && b.SslMode < SslMode.Require) b.SslMode = SslMode.Require;
        return new NpgsqlDataSourceBuilder(b.ConnectionString).Build();
    }
}
