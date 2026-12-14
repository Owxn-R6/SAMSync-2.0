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
            foreach (var d in done ?? new Done[0]) Log(db, both, d);
            both.Commit(); seen++;
        }
    }

    static void Log(NpgsqlConnection db, NpgsqlTransaction both, Done d)
    {
        // Only somebody from SAMSync's list of people can be linked to. Anybody else is named in the details
        Guid id; bool known = Guid.TryParse((d.Who ?? "").StartsWith("samsync:", StringComparison.Ordinal) ? d.Who.Substring(8) : "", out id);
        var more = new Dictionary<string, object> { { "what", d.What } };
        if (!string.IsNullOrEmpty(d.Customer)) more["customer"] = d.Customer;
        if (!known) more["by"] = d.Name;
        using (var ask = new NpgsqlCommand("INSERT INTO shared.audit_log (actor_user_id, source_app, action, entity_schema, entity_table, diff_json) VALUES (@who, 'orbit', @action, 'orbit', 'configurations', @more)", db, both))
        {
            ask.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, known ? (object)id : DBNull.Value); ask.Parameters.AddWithValue("action", d.Action); ask.Parameters.AddWithValue("more", NpgsqlDbType.Jsonb, Json.Write(more));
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
