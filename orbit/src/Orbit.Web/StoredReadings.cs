// The Snow Atlas readings the connector platform stores for SAMSync's customers (issue #91). ORBIT scores them (OrbitStore.TakeStored),
// so it no longer has to call each customer's Snow Atlas itself. Only reads. role_orbit_api can read orbit.* already (db/002).
using System;
using System.Collections.Generic;
using Npgsql;

public static class StoredReadings
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    // The latest reading per SAMSync customer that isn't archived. Fixed text, nothing from outside in it
    const string Latest = "SELECT DISTINCT ON (pc.account_id) pc.id::text, a.name, pc.checked_at, pc.detail_json::text, pc.account_id::text FROM orbit.platform_checks pc"
        + " JOIN shared.accounts a ON a.id = pc.account_id WHERE pc.source_platform = 'SnowAtlas' AND a.archived_at IS NULL"
        + " ORDER BY pc.account_id, pc.checked_at DESC";

    // Empty, not a failure, when the table can't be read yet (SamSyncCustomers.NotYet)
    public static List<StoredReading> Read(NpgsqlDataSource data)
    {
        var all = new List<StoredReading>();
        try
        {
            using (var ask = data.CreateCommand(Latest))
            using (var r = ask.ExecuteReader())
                while (r.Read())
                {
                    var reading = Parse(r.IsDBNull(3) ? "" : r.GetString(3));
                    if (reading == null || r.IsDBNull(1)) continue;
                    all.Add(new StoredReading { CheckId = r.GetString(0), AccountId = r.GetString(4), Name = r.GetString(1), CheckedAt = DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc), Reading = reading });
                }
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { return new List<StoredReading>(); }
        return all;
    }

    // A reading that isn't a JSON object is skipped, not scored
    public static Dictionary<string, object> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return Json.Read(json) as Dictionary<string, object>; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
