// Source health next to SAMSync (owner decision H(c), issue #24): whether each kind of connection in the admin console is working, and when it last synced.
// Read from shared.platform_connections and shared.connection_datasets when an admin opens the page. Only reads, and only counts and times:
// never a connection's name, address, keys or error text
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Npgsql;

public static class SourceHealth
{
    // One row per connection: its type, turned on?, failing?, last successful sync. Failing is what the admin console's poller records: an open circuit,
    // failures in a row, or a data set whose last poll failed. Fixed text, nothing from outside in it
    const string Connections = "SELECT pc.platform_type, pc.is_enabled,"
        + " pc.circuit_state <> 'Closed' OR pc.consecutive_failures > 0 OR COALESCE(bool_or(d.is_enabled AND d.last_poll_status IN ('Failed', 'Blocked')), false),"
        + " max(d.last_polled_at) FILTER (WHERE d.last_poll_status = 'Succeeded')"
        + " FROM shared.platform_connections pc LEFT JOIN shared.connection_datasets d ON d.connection_id = pc.id"
        + " WHERE pc.archived_at IS NULL GROUP BY pc.id";

    public static string Read(NpgsqlDataSource data, DateTime now)
    {
        var rows = new List<object[]>();
        try
        {
            using (var ask = data.CreateCommand(Connections))
            using (var r = ask.ExecuteReader())
                while (r.Read()) { var row = new object[r.FieldCount]; for (int i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i); rows.Add(row); }
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { rows = null; }
        return Json.Write(Build(rows, now));
    }

    // The rows added up per type, in name order. rows is null when ORBIT can't read the tables yet. Separate from the database, so the tests can check it
    public static Dictionary<string, object> Build(List<object[]> rows, DateTime now)
    {
        Func<object, string> when = o => o is DateTime ? ((DateTime)o).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : "";
        var types = (rows ?? new List<object[]>()).Where(r => r[0] is string).GroupBy(r => (string)r[0], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var on = g.Where(r => r[1] is bool && (bool)r[1]).ToList();
                var last = on.Select(r => r[3]).OfType<DateTime>().DefaultIfEmpty().Max();
                return (object)new Dictionary<string, object> { { "type", g.Key }, { "on", on.Count }, { "off", g.Count() - on.Count },
                    { "failing", on.Count(r => r[2] is bool && (bool)r[2]) }, { "last", last == default(DateTime) ? "" : when(last) } };
            }).ToList();
        return new Dictionary<string, object> { { "ok", true }, { "read", rows != null }, { "at", when(now) }, { "sources", types } };
    }
}
