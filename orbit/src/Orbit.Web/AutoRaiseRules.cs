// Whether ORBIT may raise ServiceNow cases by itself, and for whom: the admin console's Automatic raising settings (platform.servicenow_auto_raise, db/069). ORBIT can only read them.
using System;
using System.Collections.Generic;
using Npgsql;

public static class AutoRaiseRules
{
    // One row for each customer it covers. Each customer has only one connection their cases can go on, and it counts only when that one is enabled and switched on.
    // KEEP IN STEP: the choice of connection in platform.record_orbit_servicenow_request (db/069), which is where the request then goes
    public const string Covered = "SELECT p.account::text, p.connection::text, s.switched_on_at, s.include_amber, s.kinds, s.readings_before_raising, s.max_per_customer_per_day, s.max_per_day"
        + " FROM (SELECT DISTINCT ON (a.id) a.id AS account, c.id AS connection, c.is_enabled FROM shared.accounts a"
        + " JOIN shared.platform_connections c ON c.archived_at IS NULL AND c.platform_type = 'ServiceNow' AND (c.account_id IS NULL OR c.account_id = a.id)"
        + " WHERE a.archived_at IS NULL ORDER BY a.id, (c.account_id IS NOT DISTINCT FROM a.id) DESC, c.is_enabled DESC, c.created_at) p"
        + " JOIN platform.servicenow_auto_raise s ON s.connection_id = p.connection"
        + " WHERE p.is_enabled AND s.is_on AND s.switched_on_at IS NOT NULL AND (s.all_customers OR p.account = ANY (s.account_ids))";

    // Nobody covered means off. So does not being able to read it: no table yet, not allowed, or no answer from the database.
    // The last two are told to problem, or the admin console would say it's on and nobody would know why nothing happens
    public static List<AutoRules> Read(NpgsqlDataSource data, Action<string> problem = null)
    {
        var all = new List<AutoRules>();
        try
        {
            using (var ask = data.CreateCommand(Covered))
            using (var r = ask.ExecuteReader())
                while (r.Read())
                    all.Add(new AutoRules { Account = r.GetString(0), Connection = r.GetString(1), Since = DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc), Amber = r.GetBoolean(3), Kinds = r.GetFieldValue<string[]>(4),
                        Readings = r.GetInt32(5), PerCustomer = r.GetInt32(6), PerDay = r.GetInt32(7) });
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UndefinedTable) { return new List<AutoRules>(); }   // db/069 hasn't been run here
        catch (NpgsqlException e) { problem?.Invoke(e.SqlState ?? "no answer from the database"); return new List<AutoRules>(); }
        return all;
    }
}
