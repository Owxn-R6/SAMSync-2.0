// The Snow Atlas readings the connector platform stores for SAMSync's customers (issue #91). ORBIT scores them (OrbitStore.TakeStored),
// so it no longer has to call each customer's Snow Atlas itself. Only reads. role_orbit_api can read orbit.* already (db/002).
using System;
using System.Collections.Generic;
using Npgsql;

public static class StoredReadings
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    // The latest reading per SAMSync customer that isn't archived (SnowAtlas or SnowSLM). Fixed text, nothing from outside in it
    const string Latest = "SELECT DISTINCT ON (pc.account_id) pc.id::text, a.name, pc.checked_at, pc.detail_json::text, pc.account_id::text, pc.source_platform FROM orbit.platform_checks pc"
        + " JOIN shared.accounts a ON a.id = pc.account_id WHERE pc.source_platform IN ('SnowAtlas', 'SnowSLM') AND a.archived_at IS NULL"
        + " ORDER BY pc.account_id, pc.checked_at DESC";

    // Issue #548: each publisher whose licence shortfall has grown in about four weeks (db/128). Fixed text, nothing from outside in it
    const string Drift = "SELECT account_id::text, publisher, shortfall, was_shortfall, since_date::text FROM shared.licence_position_drift ORDER BY account_id, shortfall - was_shortfall DESC, publisher";

    // Issue #553: each customer's NPS and CSAT from their contacts' answers (db/138). Fixed text, nothing from outside in it
    const string Survey = "SELECT account_id::text, nps_responses, nps, csat_responses, csat_average::float8, last_response_on::text FROM shared.account_survey_summary";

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
                    all.Add(new StoredReading { CheckId = r.GetString(0), AccountId = r.GetString(4), Name = r.GetString(1), CheckedAt = DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc), SourcePlatform = r.IsDBNull(5) ? "SnowAtlas" : r.GetString(5), Reading = reading });
                }
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { return new List<StoredReading>(); }
        var drift = ReadDrift(data);
        foreach (var one in all) { List<Dictionary<string, object>> mine; one.LicenceDrift = drift.TryGetValue(one.AccountId, out mine) ? mine : new List<Dictionary<string, object>>(); }
        var surveys = ReadSurveys(data);
        foreach (var one in all) { Dictionary<string, object> mine; one.Surveys = surveys.TryGetValue(one.AccountId, out mine) ? mine : null; }
        return all;
    }

    // By account. Empty until db/138 has run, so the scores still come in without it
    public static Dictionary<string, Dictionary<string, object>> ReadSurveys(NpgsqlDataSource data)
    {
        var by = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        try
        {
            using (var ask = data.CreateCommand(Survey))
            using (var r = ask.ExecuteReader())
                while (r.Read())
                    by[r.GetString(0)] = new Dictionary<string, object> { { "npsAnswers", r.GetInt32(1) }, { "nps", r.IsDBNull(2) ? null : (object)r.GetInt32(2) },
                        { "csatAnswers", r.GetInt32(3) }, { "csat", r.IsDBNull(4) ? null : (object)r.GetDouble(4) }, { "last", r.GetString(5) } };
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { }
        return by;
    }

    // By account. Empty until db/128 has run, so the scores still come in without it
    public static Dictionary<string, List<Dictionary<string, object>>> ReadDrift(NpgsqlDataSource data)
    {
        var by = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
        try
        {
            using (var ask = data.CreateCommand(Drift))
            using (var r = ask.ExecuteReader())
                while (r.Read())
                {
                    List<Dictionary<string, object>> list;
                    if (!by.TryGetValue(r.GetString(0), out list)) by[r.GetString(0)] = list = new List<Dictionary<string, object>>();
                    list.Add(new Dictionary<string, object> { { "publisher", r.GetString(1) }, { "shortfall", r.GetInt32(2) }, { "was", r.GetInt32(3) }, { "since", r.GetString(4) } });
                }
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { }
        return by;
    }

    // A reading that isn't a JSON object is skipped, not scored
    public static Dictionary<string, object> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return Json.Read(json) as Dictionary<string, object>; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
