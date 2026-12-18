// Keeps ORBIT's saved work in the PostgreSQL database it shares with SAMSync, in a table made for ORBIT: orbit.configurations (db/002 in SAMSync's repository).
// It's one row holding the same information as the file on a PC. It needs no change to the database.
// The log goes in shared.audit_log instead, marked orbit, so the admin console shows it next to SAMSync's
// TO CHANGE, once agreed with Owen: move customers, contacts and cases to the shared.* tables, so they're only entered once for both
using System;
using System.Collections.Generic;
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
            foreach (var d in done ?? new Done[0]) { Log(db, both, d); if (d.Paper != null) File(db, both, d); }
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
