// Keeps ORBIT's saved work in the PostgreSQL database it shares with SAMSync, in a table made for ORBIT: orbit.configurations (db/002 in SAMSync's repository).
// It's one row holding the same information as the file on a PC. It needs no change to the database.
// The log goes in shared.audit_log instead, marked orbit, so the admin console shows it next to SAMSync's
// Customers added here, their account manager, Intelligence and CJT contacts and aligned consultant also go in SAMSync's tables (issue #24, db/056), so they're
// entered once for both. Cases already come from shared.cases
using System;
using System.Collections.Generic;
using System.Linq;
using Npgsql;
using NpgsqlTypes;

public sealed class PostgresWork : ISavedWork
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
            foreach (var d in done ?? new Done[0]) { Log(db, both, d); if (d.Paper != null) File(db, both, d); if (d.Shared != null) Share(db, both, d); }
            both.Commit(); seen++;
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
            "SAMSync has no customer called " + customer + ", so nothing was saved.", "SAMSync has more than one customer called " + customer + ", so nothing was saved. Ask an admin to sort that out in SAMSync.");
        Func<string, string, Guid> person = (sql, name) => One(db, both, sql, name, "SAMSync has nobody called " + name + ", so nothing was saved.", "SAMSync has more than one " + name + ", so nothing was saved.");
        const string Active = "SELECT id FROM shared.users WHERE full_name = @n AND is_active AND archived_at IS NULL";
        // Marked as set by hand, so the ServiceNow sync leaves it alone from now on (owner decision, 22 Dec). "" clears it
        if (s.Am != null)
            run("UPDATE shared.accounts SET account_manager = NULLIF(@am, ''), account_manager_set_locally_at = now(), updated_at = now(), updated_by_user_id = @who WHERE id = @a", new object[] { "am", s.Am, "a", account });
        if (s.Managed != null || s.Intel != null || s.Cjt != null)
        {
            // The Intelligence contact is picked from SAMSync's IntelligenceAnalyst list, as on SAMSync's account page, which then drops the older user link
            object intel = s.Intel == null ? null : (object)person("SELECT id FROM samsync.lookup_catalog WHERE category = 'IntelligenceAnalyst' AND is_active AND display_name = @n", s.Intel);
            object cjt = string.IsNullOrEmpty(s.Cjt) ? null : (object)person(Active, s.Cjt);
            run("INSERT INTO samsync.account_profiles (account_id, created_by_user_id, updated_by_user_id) VALUES (@a, @who, @who) ON CONFLICT (account_id) DO NOTHING", new object[] { "a", account });
            run("UPDATE samsync.account_profiles SET is_managed_service = COALESCE(@managed::boolean, is_managed_service),"
                + " intel_analyst_lookup_id = COALESCE(@intel::uuid, intel_analyst_lookup_id), intel_analyst_user_id = CASE WHEN @intel::uuid IS NULL THEN intel_analyst_user_id END,"
                + " cjt_contact_user_id = CASE WHEN @clearCjt THEN NULL ELSE COALESCE(@cjt::uuid, cjt_contact_user_id) END, updated_at = now(), updated_by_user_id = @who WHERE account_id = @a",
                new object[] { "a", account, "managed", s.Managed, "intel", intel, "cjt", cjt, "clearCjt", s.Cjt == "" });
        }
        if (s.Plats != null) Platforms(db, both, account, who, s.Plats, customer);
        // The project ORBIT shows the consultant of. None open in SAMSync: it stays ORBIT's alone. KEEP IN STEP with db/056 and ssProject in services-and-people.js
        if (s.Align != null)
            run("UPDATE samsync.consultancy_projects SET consultant_user_id = @u, updated_at = now(), updated_by_user_id = @who WHERE id = (SELECT id FROM samsync.consultancy_projects"
                + " WHERE account_id = @a AND archived_at IS NULL AND lower(status_code) NOT IN ('completed', 'closed', 'cancelled', 'canceled', 'signed off')"
                + " ORDER BY consultant_user_id IS NOT NULL DESC, created_at DESC LIMIT 1)", new object[] { "a", account, "u", person(Active, s.Align) });
    }

    // A customer's platforms as their SAMSync products (owner decision H(b)), the way the feed reads them back (SamSyncCustomers.Platform). A platform they don't
    // have gets SAMSync's product for it, the first by name, and one they no longer have is archived. One that comes from an ID SAMSync keeps can't be taken off here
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
        var have = rows("SELECT ap.id, p.product_name FROM shared.account_products ap JOIN shared.products p ON p.id = ap.product_id WHERE ap.account_id = @a AND ap.archived_at IS NULL", null)
            .Select(r => new { Id = (Guid)r[0], Plat = SamSyncCustomers.Platform((string)r[1]) }).Where(x => x.Plat != null).ToList();
        var fromIds = rows("SELECT identifier_type FROM shared.account_identifiers WHERE account_id = @a AND archived_at IS NULL AND mapping_status <> 'Ignored'", null)
            .Select(r => SamSyncCustomers.Platform(r[0] as string)).Where(x => x != null).ToList();
        var stuck = fromIds.Where(x => !want.Contains(x)).Distinct().ToList();
        if (stuck.Count > 0) throw new NotShared(customer + "'s " + string.Join(" and ", stuck) + " comes from an ID kept in SAMSync, so nothing was saved. Change it on the account there.");
        foreach (var x in have.Where(x => !want.Contains(x.Plat)))
            rows("UPDATE shared.account_products SET archived_at = now(), updated_at = now(), updated_by_user_id = @who WHERE id = @id", c => c.Parameters.AddWithValue("id", x.Id));
        var products = rows("SELECT id, product_name FROM shared.products WHERE archived_at IS NULL AND NOT is_connector ORDER BY product_name", null);
        foreach (var plat in want.Where(p => !have.Any(x => x.Plat == p) && !fromIds.Contains(p)))
        {
            var product = products.FirstOrDefault(r => SamSyncCustomers.Platform((string)r[1]) == plat);
            if (product == null) throw new NotShared("SAMSync has no product for " + plat + ", so nothing was saved.");
            rows("INSERT INTO shared.account_products (account_id, product_id, created_by_user_id, updated_by_user_id) VALUES (@a, @p, @who, @who)", c => c.Parameters.AddWithValue("p", (Guid)product[0]));
        }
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
        var b = new NpgsqlConnectionStringBuilder(connection) { ApplicationName = "orbit", Timeout = 15, CommandTimeout = 20, MaxPoolSize = 10, IncludeErrorDetail = false };
        if (b.Host != "localhost" && b.Host != "127.0.0.1" && b.SslMode < SslMode.Require) b.SslMode = SslMode.Require;
        return new NpgsqlDataSourceBuilder(b.ConnectionString).Build();
    }
}
