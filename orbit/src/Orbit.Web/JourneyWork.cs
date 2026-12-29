// Saves Customer Journey's work in the tables ORBIT shares with Sync (db/118), so a call booked or written up here is the same one Sync shows.
// Journey.cs has already checked who may do it and what they sent. Each change is saved together with its log line, or not at all
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Npgsql;
using NpgsqlTypes;

public sealed class JourneyWork(NpgsqlDataSource open) : IJourney
{
    // When a row was last changed, as the pages hold it. If it's different by the time they save, somebody else got there first. KEEP IN STEP: Meetings and Deals in SamSyncCustomers.cs
    public const string Stamp = "'YYYY-MM-DD\"T\"HH24:MI:SS.US'";
    const string Same = " AND to_char(updated_at AT TIME ZONE 'UTC', " + Stamp + ") = @at";
    const string Starts = "((@day || ' ' || @time)::timestamp AT TIME ZONE 'Europe/London')";

    public void Do(string what, Dictionary<string, object> ask, string who)
    {
        try
        {
            using var db = open.OpenConnection(); using var both = db.BeginTransaction();
            var save = new Save(db, both, Person(who));
            if (what == "book") Book(save, ask);
            else if (what == "cancel") { save.Need("UPDATE samsync.calendar_events SET status = 'Cancelled', updated_at = now(), updated_by_user_id = @who WHERE id = @id::uuid AND account_id = @account::uuid AND archived_at IS NULL AND status IN ('Planned', 'Confirmed')" + Same, ask); save.Log("JourneyMeetingCancelled", "samsync", "calendar_events", Text(ask, "id"), ask); }
            else if (what == "wrote") Wrote(save, ask);
            else if (what == "follow") { save.Need("UPDATE samsync.account_activities SET follow_up_done = @done, updated_at = now(), updated_by_user_id = @who WHERE id = @id::uuid AND account_id = @account::uuid AND archived_at IS NULL", ask); save.Log("JourneyFollowUpChanged", "samsync", "account_activities", Text(ask, "id"), ask); }
            else if (what == "renewal") Renewal(save, ask);
            else if (what == "kept") Kept(save, ask);
            else if (what == "known") Known(save, ask);
            else if (what == "alertack") Alert(save, ask, "acknowledged_at = now(), acknowledged_by = @who", "UsageAlertAcknowledged");
            else if (what == "alertsnooze") Alert(save, ask, "snoozed_until = (now() AT TIME ZONE 'Europe/London')::date + @days", "UsageAlertSnoozed");
            else if (what == "services") Service(save, ask);
            else throw new JourneyRefused("bad", "That request wasn't understood.");
            both.Commit();
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { throw new JourneyRefused("notyet", "Sync's database hasn't been updated for this yet, so nothing was saved."); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { throw new JourneyRefused("bad", "There's already a service with that name."); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { throw Again(); }
        catch (NpgsqlException e) when (e is not PostgresException) { throw new JourneyRefused("offline", "ORBIT couldn't reach the database, so nothing was saved. Try again in a minute."); }
    }

    static void Book(Save save, Dictionary<string, object> ask)
    {
        string id = Text(ask, "id");
        // One Sync's rules planned becomes the booked one, so the plan never makes a second
        if (id != "") save.Need("UPDATE samsync.calendar_events SET title = @title, event_type = @kind, is_date_overridden = is_date_overridden OR scheduled_date <> @day::date, scheduled_date = @day::date, starts_at = " + Starts
            + ", duration_minutes = @mins, attendees = @people, notes = @note, organiser_user_id = @who, status = 'Confirmed', updated_at = now(), updated_by_user_id = @who"
            + " WHERE id = @id::uuid AND account_id = @account::uuid AND archived_at IS NULL AND status IN ('Planned', 'Confirmed')" + Same, ask);
        else id = save.Need("INSERT INTO samsync.calendar_events (account_id, title, event_type, scheduled_date, starts_at, duration_minutes, attendees, notes, organiser_user_id, status, created_by_user_id, updated_by_user_id)"
            + " SELECT a.id, @title, @kind, @day::date, " + Starts + ", @mins, @people, @note, @who, 'Confirmed', @who, @who FROM shared.accounts a WHERE a.id = @account::uuid AND a.archived_at IS NULL RETURNING id::text", ask);
        save.Log("JourneyMeetingBooked", "samsync", "calendar_events", id, ask);
    }

    static void Wrote(Save save, Dictionary<string, object> ask)
    {
        string id = save.Need("INSERT INTO samsync.account_activities (account_id, activity_type, activity_date, attendees, summary, outcome, follow_up_date, follow_up_owner, follow_up_owner_user_id, created_by_user_id, updated_by_user_id, source_app)"
            + " SELECT a.id, @kind, @day::date, @people, @summary, @outcome, NULLIF(@next, '')::date, NULLIF(@nextWho, ''), (SELECT min(u.id::text)::uuid FROM shared.users u WHERE u.archived_at IS NULL AND u.full_name = @nextWho HAVING count(*) = 1), @who, @who, 'orbit' FROM shared.accounts a WHERE a.id = @account::uuid AND a.archived_at IS NULL RETURNING id::text", ask);
        // The customer's own contacts who were on it, so "last spoke to" is right in Sync too (db/109)
        save.Run("INSERT INTO samsync.activity_contacts (activity_id, contact_id) SELECT @activity::uuid, c.id FROM shared.contacts c WHERE c.account_id = @account::uuid AND c.archived_at IS NULL"
            + " AND lower(btrim(c.full_name)) = ANY(regexp_split_to_array(lower(btrim(@people)), '\\s*[,;]\\s*')) ON CONFLICT DO NOTHING", new Dictionary<string, object>(ask) { ["activity"] = id });
        // The meeting it was about is done. If somebody has already marked it, that's fine
        if (Text(ask, "id") != "") save.Run("UPDATE samsync.calendar_events SET status = 'Completed', updated_at = now(), updated_by_user_id = @who WHERE id = @id::uuid AND account_id = @account::uuid AND archived_at IS NULL AND status IN ('Planned', 'Confirmed')", ask);
        save.Log("JourneyCallWritten", "samsync", "account_activities", id, ask);
    }

    // KEEP IN STEP: SetAnswer in Sync's PostgresSamSyncRepository.Renewals.cs. ORBIT may only change these columns of a renewal
    static void Renewal(Save save, Dictionary<string, object> ask)
    {
        save.Need("UPDATE shared.account_renewals SET service_id = NULLIF(@service, '')::uuid, told_by_user_id = CASE WHEN @told = '' THEN NULL WHEN told_on IS DISTINCT FROM NULLIF(@told, '')::date THEN @who ELSE told_by_user_id END, told_on = NULLIF(@told, '')::date,"
            + " answered_on = CASE WHEN @answer = '' THEN NULL WHEN answer IS DISTINCT FROM @answer THEN (now() AT TIME ZONE 'Europe/London')::date ELSE answered_on END, answer = NULLIF(@answer, ''), updated_at = now(), updated_by_user_id = @who"
            + " WHERE id = @id::uuid AND account_id = @account::uuid AND archived_at IS NULL" + Same, ask);
        save.Log("JourneyRenewalChanged", "shared", "account_renewals", Text(ask, "id"), ask);
    }

    // A renewal risk factor marked as known (issue #682). KEEP IN STEP: MarkKnown in Sync's RiskSignalsController.cs
    static void Known(Save save, Dictionary<string, object> ask)
    {
        save.Need("INSERT INTO shared.risk_factors_known (account_id, factor, facts, reason, marked_by_user_id) SELECT a.id, @factor, @facts, @reason, @who FROM shared.accounts a WHERE a.id = @account::uuid AND a.archived_at IS NULL"
            + " ON CONFLICT (account_id, factor) DO UPDATE SET facts = excluded.facts, reason = excluded.reason, marked_by_user_id = excluded.marked_by_user_id, marked_at = now()", ask);
        save.Log("RenewalRiskFactorKnown", "shared", "risk_factors_known", Text(ask, "account"), ask);
    }

    static void Kept(Save save, Dictionary<string, object> ask)
    {
        if ((bool)ask["done"]) save.Run("INSERT INTO samsync.promise_log (account_id, promise_id, done_on, created_by_user_id) VALUES (@account::uuid, @promise::uuid, @day::date, @who) ON CONFLICT (account_id, promise_id, done_on) DO NOTHING", ask);
        else save.Run("DELETE FROM samsync.promise_log WHERE account_id = @account::uuid AND promise_id = @promise::uuid AND done_on = @day::date", ask);
        save.Log("JourneyPromiseChanged", "samsync", "promise_log", Text(ask, "promise"), ask);
    }

    // Issue #682. set and action are fixed text from Do, never from the page
    static void Alert(Save save, Dictionary<string, object> ask, string set, string action)
    {
        save.Need("UPDATE shared.usage_anomalies SET " + set + ", updated_at = now() WHERE id = @id::uuid AND account_id = @account::uuid AND ended_at IS NULL AND acknowledged_at IS NULL", ask);
        save.Log(action, "shared", "usage_anomalies", Text(ask, "id"), ask);
    }

    static void Service(Save save, Dictionary<string, object> ask)
    {
        string id = Text(ask, "id");
        // Put away, never deleted: a customer can still be on it
        if (ask.ContainsKey("off")) { save.Need("UPDATE samsync.services SET archived_at = now(), updated_at = now(), updated_by_user_id = @who WHERE id = @id::uuid AND archived_at IS NULL", ask); save.Log("ServicePutAway", "samsync", "services", id, ask); return; }
        if (id != "") save.Need("UPDATE samsync.services SET name = @name, platform = @plat, if_silent = @silent, notice_amount = @amount, notice_unit = @unit, review_months = @reviews, call_days = @calls, updated_at = now(), updated_by_user_id = @who WHERE id = @id::uuid AND archived_at IS NULL", ask);
        else id = save.Need("INSERT INTO samsync.services (name, platform, if_silent, notice_amount, notice_unit, review_months, call_days, created_by_user_id, updated_by_user_id) VALUES (@name, @plat, @silent, @amount, @unit, @reviews, @calls, @who, @who) RETURNING id::text", ask);
        var kept = new List<Guid>(); int n = 0;
        foreach (var p in (List<Dictionary<string, object>>)ask["promises"])
        {
            var row = new Dictionary<string, object>(p) { ["service"] = id, ["position"] = n++ };
            string pid = Text(p, "id");
            if (pid != "") save.Need("UPDATE samsync.service_promises SET what = @what, team = @team, every_months = @every, counts_as = @counts, position = @position WHERE id = @id::uuid AND service_id = @service::uuid AND archived_at IS NULL", row);
            else pid = save.Need("INSERT INTO samsync.service_promises (service_id, what, team, every_months, counts_as, position) VALUES (@service::uuid, @what, @team, @every, @counts, @position) RETURNING id::text", row);
            kept.Add(Guid.Parse(pid));
        }
        save.Run("UPDATE samsync.service_promises SET archived_at = now() WHERE service_id = @service::uuid AND archived_at IS NULL AND NOT (id = ANY(@kept))", new Dictionary<string, object> { { "service", id }, { "kept", kept.ToArray() } });
        save.Log("ServiceSaved", "samsync", "services", id, ask);
    }

    // ------------------------------------------------------------ the numbers for a report
    // Days are UK days. closed minus opened is always the change in how many are open. Priority is left out on purpose (Customer Journey don't use it)
    const string SamSync = "SAMSync";   // the value saved on a case (RaisedVia in SharedEntities.cs)
    public const string Tickets = "WITH t AS (SELECT c.raised_via, (c.opened_at AT TIME ZONE 'Europe/London')::date AS opened,"
        + " CASE WHEN c.is_active THEN NULL ELSE (COALESCE(c.resolved_at, c.closed_at, c.servicenow_updated_at, c.updated_at) AT TIME ZONE 'Europe/London')::date END AS finished,"
        + " NOT c.is_active AND COALESCE(c.resolved_at, c.closed_at) IS NOT NULL AS known"
        + " FROM shared.cases c WHERE c.account_id = @account::uuid AND c.archived_at IS NULL AND NOT c.is_vendor_case AND c.case_source = 'ServiceNow' AND c.opened_at IS NOT NULL)"
        + " SELECT count(*) FILTER (WHERE opened BETWEEN @from::date AND @to::date)::int, count(*) FILTER (WHERE finished BETWEEN @from::date AND @to::date)::int,"
        + " count(*) FILTER (WHERE opened < @from::date AND (finished IS NULL OR finished >= @from::date))::int, count(*) FILTER (WHERE opened <= @to::date AND (finished IS NULL OR finished > @to::date))::int,"
        + " count(*) FILTER (WHERE opened BETWEEN @from::date AND @to::date AND raised_via = 'ORBIT')::int, count(*) FILTER (WHERE opened BETWEEN @from::date AND @to::date AND raised_via = 'ServiceNowCustomer')::int,"
        + " count(*) FILTER (WHERE opened BETWEEN @from::date AND @to::date AND raised_via IN ('ServiceNowTeam', '" + SamSync + "'))::int, count(*) FILTER (WHERE opened BETWEEN @from::date AND @to::date AND raised_via IN ('Unknown', 'Vendor'))::int,"
        + " count(*) FILTER (WHERE known AND finished BETWEEN @from::date AND @to::date)::int, round(avg(GREATEST(finished - opened, 0)) FILTER (WHERE known AND finished BETWEEN @from::date AND @to::date), 1)::float8,"
        + " round((percentile_cont(0.5) WITHIN GROUP (ORDER BY GREATEST(finished - opened, 0)) FILTER (WHERE known AND finished BETWEEN @from::date AND @to::date))::numeric, 1)::float8,"
        + " round(avg(@to::date - opened) FILTER (WHERE opened <= @to::date AND (finished IS NULL OR finished > @to::date)), 1)::float8 FROM t";
    static readonly string[] Counted = { "opened", "closed", "openStart", "openEnd", "byOrbit", "byCustomer", "byTeam", "notKnown", "timed", "mean", "median", "age" };
    const string Spoke = "SELECT activity_type, to_char(activity_date, 'YYYY-MM-DD'), attendees, summary, outcome, COALESCE(to_char(follow_up_date, 'YYYY-MM-DD'), ''), COALESCE(follow_up_owner, ''), follow_up_done"
        + " FROM samsync.account_activities WHERE account_id = @account::uuid AND archived_at IS NULL AND source_ref IS NULL AND activity_date BETWEEN @from::date AND @to::date ORDER BY activity_date DESC LIMIT 60";

    public Dictionary<string, object> Report(string account, string from, string to)
    {
        DateTime first = Day(from), last = Day(to); int days = (last - first).Days + 1;
        try
        {
            using var db = open.OpenConnection();
            Func<DateTime, DateTime, Dictionary<string, object>> tickets = (a, b) =>
            {
                var row = Ask(db, Tickets, account, a, b)[0]; var t = new Dictionary<string, object>();
                for (int i = 0; i < Counted.Length; i++) t[Counted[i]] = row[i];
                return t;
            };
            return new Dictionary<string, object> { { "from", from }, { "to", to }, { "tickets", tickets(first, last) }, { "before", tickets(first.AddDays(-days), first.AddDays(-1)) },
                { "spoke", Ask(db, Spoke, account, first, last).Select(r => new Dictionary<string, object> { { "kind", r[0] }, { "day", r[1] }, { "people", r[2] }, { "summary", r[3] }, { "outcome", r[4] }, { "next", r[5] }, { "nextWho", r[6] }, { "done", r[7] } }).ToList() } };
        }
        catch (PostgresException e) when (SamSyncCustomers.NotYet(e.SqlState)) { throw new JourneyRefused("notyet", "Sync's database hasn't been updated for this yet."); }
        catch (NpgsqlException) { throw new JourneyRefused("offline", "ORBIT couldn't read the numbers. Try again in a minute."); }
    }

    // sql is only ever one of the two fixed queries above
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file")]
    static List<object[]> Ask(NpgsqlConnection db, string sql, string account, DateTime from, DateTime to)
    {
        using var ask = new NpgsqlCommand(sql, db); var all = new List<object[]>();
        ask.Parameters.AddWithValue("account", account); ask.Parameters.AddWithValue("from", Day(from)); ask.Parameters.AddWithValue("to", Day(to));
        using var r = ask.ExecuteReader();
        while (r.Read()) { var row = new object[r.FieldCount]; for (int i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i); all.Add(row); }
        return all;
    }
    static DateTime Day(string d) { return DateTime.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture); }
    static string Day(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

    // ------------------------------------------------------------ one change
    static JourneyRefused Again() { return new JourneyRefused("again", "Somebody else has changed that since you opened it, so nothing was saved. Refresh the page and look again."); }
    static string Text(Dictionary<string, object> d, string k) { return d.TryGetValue(k, out var v) && v is string s ? s : ""; }
    static object Person(string who) { return Guid.TryParse((who ?? "").StartsWith("samsync:", StringComparison.Ordinal) ? who.Substring(8) : "", out var id) ? id : DBNull.Value; }

    sealed class Save(NpgsqlConnection db, NpgsqlTransaction both, object who)
    {
        // Every field goes in as a parameter, never into the words of the query
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant statements in this file")]
        NpgsqlCommand Make(string sql, Dictionary<string, object> values)
        {
            var c = new NpgsqlCommand(sql, db, both); c.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who);
            foreach (var v in values) if (sql.Contains("@" + v.Key, StringComparison.Ordinal)) c.Parameters.Add(v.Value == null ? new NpgsqlParameter(v.Key, NpgsqlDbType.Integer) { Value = DBNull.Value } : new NpgsqlParameter(v.Key, v.Value));
            return c;
        }
        public void Run(string sql, Dictionary<string, object> values) { using var c = Make(sql, values); c.ExecuteNonQuery(); }
        // Exactly one row has to change, or somebody else changed it first. Gives back the new row's id when the statement asks for it
        public string Need(string sql, Dictionary<string, object> values)
        {
            using var c = Make(sql, values);
            if (sql.EndsWith("RETURNING id::text", StringComparison.Ordinal)) return c.ExecuteScalar() as string ?? throw Again();
            if (c.ExecuteNonQuery() != 1) throw Again();
            return "";
        }
        // Which customer and which fields, never what was written: notes about a customer stay on the customer
        public void Log(string action, string schema, string table, string id, Dictionary<string, object> values)
        {
            using var c = new NpgsqlCommand("INSERT INTO shared.audit_log (actor_user_id, source_app, action, entity_schema, entity_table, entity_id, diff_json) VALUES (@who, 'orbit', @action, @schema, @table, @id, @more)", db, both);
            var more = values.Where(v => v.Key is "account" or "kind" or "day" or "time" or "answer" or "told" or "service" or "done" or "next" or "days" or "factor" or "facts" or "reason").ToDictionary(v => v.Key, v => v.Value);
            c.Parameters.AddWithValue("who", NpgsqlDbType.Uuid, who); c.Parameters.AddWithValue("action", action); c.Parameters.AddWithValue("schema", schema); c.Parameters.AddWithValue("table", table);
            c.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, Guid.TryParse(id, out var g) ? g : DBNull.Value); c.Parameters.AddWithValue("more", NpgsqlDbType.Jsonb, Json.Write(more));
            c.ExecuteNonQuery();
        }
    }
}
