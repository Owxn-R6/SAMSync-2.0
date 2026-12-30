// SAMSync's customers, for ORBIT. Read every 5 minutes from the PostgreSQL database the two apps share, so a customer added or changed in SAMSync
// shows in ORBIT on its own, and one archived there leaves. ORBIT only reads here: it never changes SAMSync's data.
//
// WHAT IT READS
//   shared.accounts, contacts, account_products + products, account_identifiers, account_renewals   ORBIT's database role can read these now
//   shared.platform_connections                 the platforms connected for one customer in the admin console: only which, never its address or keys
//   samsync.account_profiles + lookup_catalog   the customer's type, main platform, devices and their people (Intelligence analyst, SAM support, L3, ITXM)
//   samsync.account_platforms                   their other platforms
//   samsync.consultancy_projects + consultancy_tasks, project_notes   each project: its consultant, steps, dates, what it's waiting on and the latest note
//   samsync.sow_lines                           what they agreed to in a project's SOW, and who agreed it (db/141). Lines somebody took back are left out
//   samsync.services, service_promises, promise_log, calendar_events, account_activities   Customer Journey (db/118): what they bought, what we promised, and every call booked or written up. JourneyWork.cs saves these
//   shared.cases + consultancy_projects again   once an hour, the last year of them, for Team Day (Year)
// The two samsync ones need read access: db/018 grants it to role_orbit_api, and in Azure ORBIT currently uses SAMSync's own login. Without it they're skipped, access says
// so, and the Data check page under Sources shows it. Once granted they fill in at the next read, with no change here.
// Plan and field list: the "SAMSync to ORBIT data bridge" doc
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Npgsql;

// What Case drivers reads, each null when ORBIT can't read it
public sealed class DriverRows
{
    public List<object[]> Cases, Products, Spikes;
}

// What the renewal risk signals read on top of the drivers (issue #682), each null when ORBIT can't read it
public sealed class RiskRows { public List<object[]> Touched, Champions, Known; }

// What Customer Journey reads, each null when ORBIT can't read it yet
public sealed class JourneyRows { public List<object[]> Steps, Notes, Services, Promises, Meetings, Deals, Spoken, Kept, Tickets; }

public sealed class SamSyncCustomers : ISamSyncFeed, IDisposable
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5), EveryYear = TimeSpan.FromHours(1);
    readonly NpgsqlDataSource data;
    readonly Timer timer;
    Dictionary<string, object> latest, year;
    DateTime yearAt;
    int v, busy, again;

    public SamSyncCustomers(NpgsqlDataSource data, bool start = true)
    {
        this.data = data;
        if (start) timer = new Timer(_ => Read(), null, TimeSpan.FromSeconds(5), Every);
    }
    public Dictionary<string, object> Latest { get { return Volatile.Read(ref latest); } }
    public Dictionary<string, object> Year { get { return Volatile.Read(ref year); } }
    public void Dispose() { if (timer != null) timer.Dispose(); }

    // One read. A failed one keeps the customers from the last good read, and says it failed. The reason is a code only: an error's text could hold a customer's name
    public void Read()
    {
        // One at a time. Somebody who has just saved something while another read is running gets a fresh one straight after it, or they wouldn't see it for 5 minutes
        if (Interlocked.Exchange(ref busy, 1) == 1) { Volatile.Write(ref again, 1); return; }
        try
        {
            Dictionary<string, object> next;
            try
            {
                using (var db = data.OpenConnection())
                    next = Build(Rows(db, Accounts), Rows(db, Contacts), Rows(db, Products), Rows(db, Ids), Rows(db, Renewals), Maybe(db, Profiles), Maybe(db, Projects), DateTime.UtcNow, Rows(db, Users), Maybe(db, Cases), Maybe(db, Primaries), Maybe(db, ContactTimes), Maybe(db, Hot), Maybe(db, CaseSites), Maybe(db, Cjts), Maybe(db, LocalAm), Maybe(db, Analysts), Maybe(db, CaseIssues), Maybe(db, Connected), Maybe(db, Asked), Maybe(db, VendorLinks), recent: Maybe(db, Recent), sow: Maybe(db, Sow), alerts: Maybe(db, Alerts), otherPlatforms: Maybe(db, OtherPlatforms), risk: new RiskRows { Touched = Maybe(db, LastTouch), Champions = Maybe(db, ChampionSeen), Known = Maybe(db, KnownFactors) }, drivers: new DriverRows { Cases = Maybe(db, DriverCases), Products = Maybe(db, CaseProducts), Spikes = Maybe(db, SpikeSettings) }, journey:
                        new JourneyRows { Steps = Maybe(db, Steps), Notes = Maybe(db, Notes), Services = Maybe(db, Services), Promises = Maybe(db, Promises), Meetings = Maybe(db, Meetings), Deals = Maybe(db, Deals), Spoken = Maybe(db, Spoken), Kept = Maybe(db, KeptOnes), Tickets = Maybe(db, Tickets) });
            }
            catch (Exception e)
            {
                var last = Latest;
                next = new Dictionary<string, object> { { "at", last == null ? "" : last["at"] }, { "ok", false }, { "error", e is NpgsqlException ? "offline" : "fault" },
                    { "access", last == null ? new Dictionary<string, object>() : last["access"] }, { "customers", last == null ? new List<object>() : last["customers"] },
                    { "consultants", Kept(last, "consultants") }, { "people", Kept(last, "people") }, { "analysts", Kept(last, "analysts") }, { "services", Kept(last, "services") } };
            }
            next["v"] = Interlocked.Increment(ref v);
            Volatile.Write(ref latest, next);
            // Apart from the read above, so that a problem here never costs anybody their customers. It keeps the last good one and tries again in 5 minutes
            if (DateTime.UtcNow - yearAt >= EveryYear)
                try
                {
                    using (var db = data.OpenConnection()) Volatile.Write(ref year, BuildYear(Maybe(db, YearCases), Maybe(db, YearProjects), DateTime.UtcNow, Maybe(db, YearOrbit)));
                    yearAt = DateTime.UtcNow;
                }
                catch (Exception) { }
        }
        finally { Volatile.Write(ref busy, 0); }
        if (Interlocked.Exchange(ref again, 0) == 1) Read();
    }

    static object Kept(Dictionary<string, object> last, string key) { object o; return last != null && last.TryGetValue(key, out o) ? o : new List<object>(); }

    const string Accounts = "SELECT id::text, name, servicenow_account_id, account_manager, is_active, is_lapsed FROM shared.accounts WHERE archived_at IS NULL";
    // The lead contact is the one picked as primary on SAMSync's account page. servicenow_contact_id is set on those that came from ServiceNow
    const string Contacts = "SELECT account_id::text, full_name, job_role, is_lead_contact, servicenow_contact_id IS NOT NULL, COALESCE(servicenow_contact_id, ''), updated_at"
        + " FROM shared.contacts WHERE archived_at IS NULL ORDER BY is_lead_contact DESC, full_name";
    // Main and backup contacts, from what the admin console's ServiceNow sync keeps of each record (shared.connector_records, read-only for ORBIT since db/012).
    // Primaries: each account's primary contact (customer_account.primary_contact, a contact's sys_id; with sysparm_display_value=all it's {value, display_value}).
    // ContactTimes: when ServiceNow last changed each contact, for the backup: the most recently changed contact after the main one
    const string Primaries = "SELECT canonical_entity_id::text, CASE jsonb_typeof(payload_json -> 'primary_contact') WHEN 'object' THEN payload_json -> 'primary_contact' ->> 'value'"
        + " ELSE payload_json ->> 'primary_contact' END FROM shared.connector_records"
        + " WHERE platform_type = 'ServiceNow' AND dataset_key = 'accounts' AND archived_at IS NULL AND canonical_entity_id IS NOT NULL";
    const string ContactTimes = "SELECT external_id, source_updated_at FROM shared.connector_records"
        + " WHERE platform_type = 'ServiceNow' AND dataset_key = 'contacts' AND archived_at IS NULL AND source_updated_at IS NOT NULL";
    // Customers SAMSync has made HOT: since when and why (samsync.hot_customer_periods, db/028 and 029; the open spell has no end yet)
    const string Hot = "SELECT account_id::text, started_at, reason FROM samsync.hot_customer_periods WHERE ended_at IS NULL ORDER BY started_at DESC NULLS LAST";
    // Open cases, the same ones SAMSync's Cases page shows as Active: ServiceNow's (from the admin console's ServiceNow sync) and Flexera's vendor cases
    // (from the Flexera case job). A vendor case may have no account: it then belongs to whoever's ServiceNow case gives its number as the customer reference.
    // The newer columns come from db/024, 026, 027 and 074. Before those have run, cases are skipped (NotYet) and the rest still comes across
    const string Cases = "SELECT c.account_id::text, c.id::text, c.case_number, c.short_description, c.state, c.priority, c.opened_at,"
        + " COALESCE(c.servicenow_updated_at, c.updated_at), COALESCE(NULLIF(c.servicenow_assigned_to_name, ''), u.full_name), c.is_vendor_case, c.vendor_name,"
        + " c.customer_reference, c.case_source, c.is_hot_case, c.servicenow_case_id, c.raised_via, c.assignment_group FROM shared.cases c LEFT JOIN shared.users u ON u.id = c.assigned_user_id"
        + " WHERE c.archived_at IS NULL AND c.is_active AND (c.account_id IS NOT NULL OR c.is_vendor_case)"
        + " ORDER BY COALESCE(c.servicenow_updated_at, c.updated_at) DESC";
    // The ORBIT problem each case was raised for: ORBIT's request (platform.record_orbit_servicenow_request, db/054) carries correlation_id 'ORBIT|<problem>',
    // and once sent its job's external_id is the case's ServiceNow id. Last, whether ORBIT raised it by itself (NotSentList.cs). Separate, so without the platform grant only this is missing
    public const string CaseIssues = "SELECT c.id::text, substring(j.payload_json ->> 'correlation_id' FROM '^ORBIT\\|(.+)$'), COALESCE(j.payload_json ->> 'raised_automatically', '') = 'true' FROM shared.cases c"
        + " JOIN platform.outbound_sync_jobs j ON j.source_app = 'orbit' AND j.external_id IN (c.servicenow_case_id, c.case_number)"
        + " WHERE c.archived_at IS NULL AND c.is_active AND j.payload_json ->> 'correlation_id' LIKE 'ORBIT|_%'";
    // The problems a case has been asked for and that has no case to show yet, or one that's still open: the customer, the problem, when, and whether ORBIT asked by itself. A customer is found by their
    // ServiceNow id, or by name when the request has none. KEEP IN STEP: when db/070 gives back the request it already has, instead of making another
    public const string Asked = "SELECT a.id::text, substring(j.payload_json ->> 'correlation_id' FROM '^ORBIT\\|(.+)$'), j.created_at, COALESCE(j.payload_json ->> 'raised_automatically', '') = 'true' FROM platform.outbound_sync_jobs j"
        + " JOIN shared.accounts a ON a.archived_at IS NULL AND j.payload_json ->> 'account' IN (a.servicenow_account_id, a.name)"
        + " WHERE j.source_app = 'orbit' AND j.entity_table = 'orbit.case_requests' AND j.payload_json ->> 'correlation_id' LIKE 'ORBIT|_%'"
        + " AND NOT EXISTS (SELECT 1 FROM shared.cases c WHERE j.external_id <> '' AND j.external_id IN (c.servicenow_case_id, c.case_number) AND NOT c.is_active)";
    // Vendor cases linked by hand to a customer case in Sync (db/095, issue #484). Separate, so before that script runs only these links are missing
    public const string VendorLinks = "SELECT vendor_case_id::text, customer_case_id::text FROM shared.vendor_case_links";
    // The case numbers in a Vendor Reference: people write two, with notes ("05137938 / NEW 05140127"). KEEP IN STEP with VENDOR_REF in frontend/src/data/caseColumns.ts
    static readonly Regex VendorRef = new Regex("[A-Za-z]*[0-9]{5,}", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    // ServiceNow's web address, from its connection in the admin console, so each case can open there. Only the address: ORBIT never reads the connection's keys
    // For Case drivers (issue #682): every customer's cases, finished ones too, from this month and the 90 days before it. Then the product of each case that's linked
    // to a problem naming one (db/096), which is the only way a case's product is known, and the spike settings
    public const string DriverCases = "SELECT c.account_id::text, c.id::text, c.case_number, c.short_description, c.category, to_char(c.opened_at AT TIME ZONE 'UTC', 'YYYY-MM-DD'), c.is_vendor_case, c.servicenow_case_id"
        + " FROM shared.cases c WHERE c.archived_at IS NULL AND c.account_id IS NOT NULL AND c.opened_at >= date_trunc('month', now()) - interval '92 days' ORDER BY c.opened_at DESC";
    public const string CaseProducts = "SELECT pc.case_id::text, p.product FROM samsync.problem_cases pc JOIN samsync.problems p ON p.id = pc.problem_id WHERE p.archived_at IS NULL AND COALESCE(p.product, '') <> ''";
    public const string SpikeSettings = "SELECT value::text FROM shared.app_settings WHERE key = 'health_score_settings'";
    // For the renewal risk signals (issue #682). KEEP IN STEP with Sync's GetLastTouchAsync and RiskSignals.cs
    public const string LastTouch = "SELECT account_id::text, to_char(max(activity_date), 'YYYY-MM-DD') FROM samsync.account_activities WHERE archived_at IS NULL GROUP BY account_id";
    // A customer only has a row's date when every champion has one: with one missing, nobody can say the champions are quiet
    public const string ChampionSeen = "SELECT account_id::text, CASE WHEN count(*) = count(application_last_active_at) THEN to_char(max(application_last_active_at) AT TIME ZONE 'UTC', 'YYYY-MM-DD') END"
        + " FROM shared.contacts WHERE archived_at IS NULL AND stakeholder_role = 'Champion' GROUP BY account_id";
    public const string KnownFactors = "SELECT account_id::text, factor, facts FROM shared.risk_factors_known";
    const string CaseSites = "SELECT DISTINCT base_url FROM shared.platform_connections WHERE platform_type = 'ServiceNow' AND is_enabled AND archived_at IS NULL AND base_url IS NOT NULL";
    // SAMSync's active people, with their role and team: the CJT contact picker lists them all, the aligned consultant picker its Consultants and Leads
    const string Users = "SELECT full_name, app_role, COALESCE(team_name, '') FROM shared.users WHERE is_active AND archived_at IS NULL ORDER BY full_name";
    // Who can be a customer's Intelligence contact: Sync's people who can be assigned work (issue #486), as on its account page and in ORBIT's save (PostgresWork.Share).
    // Read through to_jsonb so this still works before db/098 has run. KEEP IN STEP with PostgresWork.Assignable
    const string Analysts = "SELECT full_name FROM shared.users u WHERE is_active AND archived_at IS NULL AND COALESCE((to_jsonb(u) ->> 'can_be_assigned')::boolean, true) ORDER BY full_name";
    // A Snow Atlas licence that has ended (db/073, issue #435) isn't a platform any more. Read through to_jsonb so this still works before db/073 has run
    public const string Products = "SELECT ap.account_id::text, p.product_name FROM shared.account_products ap JOIN shared.products p ON p.id = ap.product_id WHERE ap.archived_at IS NULL AND p.archived_at IS NULL AND to_jsonb(ap) ->> 'ended_at' IS NULL ORDER BY p.product_name";
    const string Ids = "SELECT account_id::text, identifier_type FROM shared.account_identifiers WHERE archived_at IS NULL AND account_id IS NOT NULL AND mapping_status <> 'Ignored'";
    // Connecting a customer in the admin console puts them on that platform everywhere in ORBIT, whether or not SAMSync has the product (Rob, 23 Dec 2026). One that's
    // switched off still counts, because they're still on the platform; a removed one doesn't. A connection several customers share (SLM / SPE) names nobody, so it adds nobody
    public const string Connected = "SELECT DISTINCT account_id::text, platform_type FROM shared.platform_connections WHERE account_id IS NOT NULL AND archived_at IS NULL";
    // Issue #682: unusual device and shortfall changes nobody has acknowledged or snoozed (db/156). Counts only
    public const string Alerts = "SELECT account_id::text, id::text, metric, source, value, usual, to_char(reading_date, 'YYYY-MM-DD') FROM shared.usage_anomalies"
        + " WHERE ended_at IS NULL AND acknowledged_at IS NULL AND (snoozed_until IS NULL OR snoozed_until <= (now() AT TIME ZONE 'Europe/London')::date) ORDER BY detected_on DESC, metric";
    const string Renewals = "SELECT account_id::text, end_date FROM shared.account_renewals WHERE archived_at IS NULL AND NOT is_expired AND end_date IS NOT NULL";
    // Three people are Sync users (issue #486). A name from the old people lists (lookup_catalog, db/016) that db/098 couldn't match to anyone still shows.
    // ITXM is a typed name (db/108, issue #535), read through to_jsonb so this still works before 108 has run; until then the old user or list name shows
    const string Profiles = "SELECT p.account_id::text, p.customer_type, pl.display_name, p.device_count, p.next_renewal_date, p.is_managed_service,"
        + " COALESCE(ia.full_name, ial.display_name), COALESCE(ss.full_name, ssl.display_name), COALESCE(l3.full_name, l3l.display_name), COALESCE(to_jsonb(p) ->> 'itxm_specialist', it.full_name, itl.display_name), p.is_hot_customer, p.hot_level_code"
        + " FROM samsync.account_profiles p LEFT JOIN samsync.lookup_catalog pl ON pl.id = p.platform_lookup_id"
        + " LEFT JOIN shared.users ia ON ia.id = p.intel_analyst_user_id LEFT JOIN shared.users ss ON ss.id = p.sam_support_user_id"
        + " LEFT JOIN shared.users l3 ON l3.id = p.l3_escalation_user_id LEFT JOIN shared.users it ON it.id = p.itxm_specialist_user_id"
        + " LEFT JOIN samsync.lookup_catalog ial ON ial.id = p.intel_analyst_lookup_id LEFT JOIN samsync.lookup_catalog ssl ON ssl.id = p.sam_support_lookup_id"
        + " LEFT JOIN samsync.lookup_catalog l3l ON l3l.id = p.l3_escalation_lookup_id LEFT JOIN samsync.lookup_catalog itl ON itl.id = p.itxm_specialist_lookup_id"
        + " WHERE p.archived_at IS NULL";
    // The customer's platforms besides the main one (db/161). Separate, so before 161 has run only these are missing
    public const string OtherPlatforms = "SELECT account_id::text, platform FROM samsync.account_platforms WHERE NOT is_main";
    // From db/056 (issue #24): the CJT contact, and the customers whose account manager was set by hand, which the ServiceNow sync no longer changes.
    // Separate from the queries above so that, before 056 has run, only these are missing
    const string Cjts = "SELECT p.account_id::text, u.full_name FROM samsync.account_profiles p JOIN shared.users u ON u.id = p.cjt_contact_user_id WHERE p.archived_at IS NULL";
    const string LocalAm = "SELECT id::text FROM shared.accounts WHERE archived_at IS NULL AND account_manager_set_locally_at IS NOT NULL";
    // due_on and waiting_on are db/118's, completed_at db/111's. Read through to_jsonb so this still works before it has run.
    // The last six say how much time the project has, whether it's SOW-led (db/168), and whether its consultant and CJT are still here and in which team
    public const string Projects = "SELECT cp.account_id::text, cp.project_name, COALESCE(st.display_name, cp.status_code), cp.work_type_code, u.full_name, cp.id::text, to_char(cp.booked_at AT TIME ZONE 'Europe/London', 'YYYY-MM-DD'),"
        + " to_jsonb(cp) ->> 'due_on', to_jsonb(cp) ->> 'waiting_on', to_char((to_jsonb(cp) ->> 'completed_at')::timestamptz AT TIME ZONE 'Europe/London', 'YYYY-MM-DD'), cj.full_name, to_jsonb(cp) ->> 'estimated_hours', to_jsonb(cp) ->> 'sow_required',"
        + " CASE WHEN u.id IS NOT NULL THEN NOT u.is_active OR u.archived_at IS NOT NULL END, u.team_name, CASE WHEN cj.id IS NOT NULL THEN NOT cj.is_active OR cj.archived_at IS NOT NULL END, cj.team_name FROM samsync.consultancy_projects cp"
        + " LEFT JOIN samsync.lookup_catalog st ON st.category = 'ConsultancyStatus' AND st.code = cp.status_code"   // the words SAMSync shows: 'In Progress', not 'InProgress'
        + " LEFT JOIN shared.users u ON u.id = cp.consultant_user_id LEFT JOIN shared.users cj ON cj.id = (to_jsonb(cp) ->> 'cjt_user_id')::uuid WHERE cp.archived_at IS NULL ORDER BY cp.created_at DESC";

    // What was agreed in each project's SOW, oldest first. Only the current version's lines that still count: Sync keeps the older versions and the ones that were taken back (SowRules.Current).
    // version is db/168's, read through to_jsonb so this still works before it has run
    public const string Sow = "SELECT cp.account_id::text, cp.id::text, cp.project_name, COALESCE(cp.sow_name, ''), l.kind, l.item_type, l.item, l.quantity, l.reason, to_char(l.happened_on, 'YYYY-MM-DD'), COALESCE(c.full_name, '')"
        + " FROM samsync.sow_lines l JOIN samsync.consultancy_projects cp ON cp.id = l.project_id LEFT JOIN shared.contacts c ON c.id = l.agreed_by_contact_id"
        + " WHERE cp.archived_at IS NULL AND l.kind <> 'Taken back' AND COALESCE((to_jsonb(l) ->> 'version')::int, 1) = (SELECT max(COALESCE((to_jsonb(v) ->> 'version')::int, 1)) FROM samsync.sow_lines v WHERE v.project_id = l.project_id) AND NOT EXISTS (SELECT 1 FROM samsync.sow_lines b WHERE b.takes_back_id = l.id) ORDER BY l.happened_on, l.recorded_at, l.item_type, lower(l.item), l.id";

    // ------------------------------------------------------------ Customer Journey (db/118). Days are UK days, as text
    const string Today = "(now() AT TIME ZONE 'Europe/London')::date";
    // The steps of every project that isn't finished, in the order they're booked, and the last thing written about it. The last column is when the step last changed, which for a finished one is the day it was ticked off:
    // Sync doesn't keep that day itself, and hardly anybody changes a step after it's done
    public const string Steps = "SELECT t.project_id::text, t.task_name, t.status_code, COALESCE(u.full_name, ''), COALESCE(to_char(t.booked_at AT TIME ZONE 'Europe/London', 'YYYY-MM-DD'), ''), to_char(t.updated_at AT TIME ZONE 'Europe/London', 'YYYY-MM-DD'), to_jsonb(t) ->> 'estimated_hours', to_jsonb(t) ->> 'actual_hours' FROM samsync.consultancy_tasks t"
        + " JOIN samsync.consultancy_projects cp ON cp.id = t.project_id LEFT JOIN shared.users u ON u.id = t.assigned_user_id WHERE t.archived_at IS NULL AND cp.archived_at IS NULL"
        + " AND lower(cp.status_code) NOT IN ('completed', 'closed', 'signed off', 'cancelled', 'canceled') ORDER BY t.booked_at NULLS LAST, t.created_at, t.id";
    public const string Notes = "SELECT DISTINCT ON (project_id) project_id::text, left(body, 600), created_at, COALESCE(written_by, '') FROM samsync.project_notes ORDER BY project_id, created_at DESC";
    public const string Services = "SELECT id::text, name, platform, if_silent, notice_amount, notice_unit, review_months, call_days FROM samsync.services WHERE archived_at IS NULL ORDER BY lower(name)";
    public const string Promises = "SELECT service_id::text, id::text, what, team, every_months, counts_as FROM samsync.service_promises WHERE archived_at IS NULL ORDER BY position, id";
    // The last column of these two is when the row last changed. The page sends it back when it saves. KEEP IN STEP: Stamp in JourneyWork.cs
    const string Changed = "updated_at AT TIME ZONE 'UTC', " + JourneyWork.Stamp + ")";
    public const string Meetings = "SELECT e.account_id::text, e.id::text, e.title, e.event_type, e.status, to_char(COALESCE((e.starts_at AT TIME ZONE 'Europe/London')::date, e.scheduled_date), 'YYYY-MM-DD'), COALESCE(to_char(e.starts_at AT TIME ZONE 'Europe/London', 'HH24:MI'), ''),"
        + " COALESCE(e.duration_minutes, 0), COALESCE(u.full_name, ''), e.attendees, e.notes, COALESCE(e.join_url, ''), to_char(e." + Changed
        + " FROM samsync.calendar_events e LEFT JOIN shared.users u ON u.id = e.organiser_user_id WHERE e.archived_at IS NULL AND e.status <> 'Cancelled' AND e.scheduled_date BETWEEN " + Today + " - 400 AND " + Today + " + 400 ORDER BY e.scheduled_date, e.starts_at NULLS LAST, e.id";
    public const string Deals = "SELECT r.account_id::text, r.id::text, r.start_date, r.end_date, r.service_id::text, r.told_on, COALESCE(u.full_name, ''), COALESCE(r.answer, ''), r.answered_on, to_char(r." + Changed
        + " FROM shared.account_renewals r LEFT JOIN shared.users u ON u.id = r.told_by_user_id WHERE r.archived_at IS NULL AND NOT r.is_expired AND r.end_date >= " + Today + " - 120 ORDER BY r.end_date, r.id";
    // Everything written up in the last 13 months, the newest 20 for each customer. One with a source_ref is a document ORBIT made (db/117), which isn't speaking to them
    public const string Spoken = "SELECT account_id::text, id::text, activity_type, to_char(activity_date, 'YYYY-MM-DD'), attendees, left(summary, 600), left(outcome, 600), COALESCE(to_char(follow_up_date, 'YYYY-MM-DD'), ''), COALESCE(next_who, follow_up_owner, ''), follow_up_done, who"
        + " FROM (SELECT a.*, COALESCE(u.full_name, '') AS who, o.full_name AS next_who, row_number() OVER (PARTITION BY a.account_id ORDER BY a.activity_date DESC, a.created_at DESC) AS n FROM samsync.account_activities a LEFT JOIN shared.users u ON u.id = a.created_by_user_id LEFT JOIN shared.users o ON o.id = a.follow_up_owner_user_id"
        + " WHERE a.archived_at IS NULL AND a.source_ref IS NULL AND a.activity_date >= " + Today + " - 400) x WHERE n <= 20 ORDER BY activity_date DESC, n";
    public const string KeptOnes = "SELECT account_id::text, promise_id::text, to_char(max(done_on), 'YYYY-MM-DD') FROM samsync.promise_log GROUP BY account_id, promise_id";
    // Opened in the last 30 days, and in the 90 before that, which is what "usual" means. Never a priority: Customer Journey don't use them
    public const string Tickets = "SELECT account_id::text, count(*) FILTER (WHERE opened_at >= now() - interval '30 days')::int, count(*) FILTER (WHERE opened_at < now() - interval '30 days')::int FROM shared.cases"
        + " WHERE archived_at IS NULL AND NOT is_vendor_case AND case_source = 'ServiceNow' AND account_id IS NOT NULL AND opened_at >= now() - interval '120 days' GROUP BY account_id";

    // SAM Technical's ServiceNow cases from the last 13 months, finished ones too. Days are UK days. Only the dates and ServiceNow's id: no customer, title or person, because Team Day only counts them.
    // Finished means not active any more (SharedCase.ActiveFor). SAMSync files a cancelled case as Closed, so those count as finished too
    // CAREFUL: a case only gets its finish date if the ServiceNow connection's filter in the admin console lets finished cases through. With active=true in it, they'd look open for ever
    const string CaseDays = "to_char(c.opened_at AT TIME ZONE 'Europe/London', 'YYYY-MM-DD'),"
        + " CASE WHEN c.is_active THEN '' ELSE to_char(COALESCE(c.resolved_at, c.closed_at, c.servicenow_updated_at, c.updated_at) AT TIME ZONE 'Europe/London', 'YYYY-MM-DD') END";
    const string YearCases = "SELECT COALESCE(c.servicenow_case_id, ''), " + CaseDays + " FROM shared.cases c WHERE c.archived_at IS NULL AND NOT c.is_vendor_case AND c.case_source = 'ServiceNow' AND c.assignment_group ILIKE '%SAM Technical%'"
        + " AND c.opened_at >= now() - interval '13 months'";
    // SAM Technical's cases raised or finished since Monday of last week, or finished this month, for their Team actions and Monday meeting: what came in, who raised it, who has it and when it was finished. Weeks and months are UK ones
    public const string Recent = "SELECT a.name, c.case_number, c.short_description, " + CaseDays + ", c.raised_via, COALESCE(NULLIF(c.servicenow_assigned_to_name, ''), u.full_name), c.servicenow_case_id"
        + " FROM shared.cases c JOIN shared.accounts a ON a.id = c.account_id LEFT JOIN shared.users u ON u.id = c.assigned_user_id"
        + " WHERE c.archived_at IS NULL AND a.archived_at IS NULL AND NOT c.is_vendor_case AND c.case_source = 'ServiceNow' AND c.case_number IS NOT NULL AND c.assignment_group ILIKE '%SAM Technical%'"
        + " AND (c.opened_at AT TIME ZONE 'Europe/London' >= date_trunc('week', now() AT TIME ZONE 'Europe/London') - interval '7 days'"
        + " OR (NOT c.is_active AND COALESCE(c.resolved_at, c.closed_at, c.servicenow_updated_at, c.updated_at) AT TIME ZONE 'Europe/London' >= LEAST(date_trunc('month', now() AT TIME ZONE 'Europe/London'), date_trunc('week', now() AT TIME ZONE 'Europe/London') - interval '7 days'))) ORDER BY c.opened_at DESC LIMIT 1000";
    // The cases ORBIT raised, open or not, with the problem each was for (the same link as CaseIssues), the team that raised it, when ORBIT found the problem and who knew first (NotSentList.cs). Separate, so without the platform grant only this is missing.
    // CAREFUL: until ORBIT may read that table, Team Day can't tell its own cases from customers'. It needs the grant before ORBIT sends its first real one
    public const string YearOrbit = "SELECT c.servicenow_case_id, COALESCE(a.name, ''), substring(j.payload_json ->> 'correlation_id' FROM '^ORBIT\\|(.+)$'), COALESCE(j.payload_json ->> 'raised_by_team', ''), " + CaseDays + ", COALESCE(j.payload_json ->> 'found_at', ''), COALESCE(j.payload_json ->> 'found_by', '') FROM shared.cases c"
        + " JOIN platform.outbound_sync_jobs j ON j.source_app = 'orbit' AND j.external_id IN (c.servicenow_case_id, c.case_number) LEFT JOIN shared.accounts a ON a.id = c.account_id"
        + " WHERE c.archived_at IS NULL AND c.servicenow_case_id IS NOT NULL AND c.opened_at >= now() - interval '13 months' AND j.payload_json ->> 'correlation_id' LIKE 'ORBIT|_%'";
    // Every implementation, because a customer is only new if there wasn't an earlier one (BuildYear leaves out the other kinds of project). booked_at is the day the work is booked for. created_at can't stand in for it: that's only when somebody typed it in
    const string YearProjects = "SELECT cp.account_id::text, a.name, cp.project_name, cp.work_type_code, u.full_name, to_char(cp.booked_at AT TIME ZONE 'Europe/London', 'YYYY-MM-DD'), cp.status_code"
        + " FROM samsync.consultancy_projects cp JOIN shared.accounts a ON a.id = cp.account_id LEFT JOIN shared.users u ON u.id = cp.consultant_user_id"
        + " WHERE cp.archived_at IS NULL AND a.archived_at IS NULL";

    // A case's own page in ServiceNow, or "" when ORBIT can't be sure of it: the address has to be https and the case's ServiceNow id the usual 32 letters and numbers.
    // With more than one ServiceNow connected there's no telling which one a case is in, so none is given and the page opens it in SAMSync instead
    public static string CaseUrl(List<object[]> sites, string id) { return InServiceNow(sites, id, "sn_customerservice_case.do%3Fsys_id%3D", ""); }
    // The same for a customer: the list of everything they have open. Needs their account's ServiceNow id, not its number
    public static string QueueUrl(List<object[]> sites, string id) { return InServiceNow(sites, id, "sn_customerservice_case_list.do%3Fsysparm_query%3Daccount%3D", "%5Eactive%3Dtrue"); }
    static string InServiceNow(List<object[]> sites, string id, string before, string after)
    {
        var hosts = (sites ?? new List<object[]>()).Select(r => { Uri u; return r[0] is string && Uri.TryCreate((string)r[0], UriKind.Absolute, out u) && u.Scheme == "https" ? u.GetLeftPart(UriPartial.Authority) : null; }).Where(h => h != null).Distinct().ToList();
        return hosts.Count == 1 && System.Text.RegularExpressions.Regex.IsMatch(id ?? "", "^[0-9a-fA-F]{32}\\z") ? hosts[0] + "/nav_to.do?uri=" + before + id + after : "";
    }

    // sql is only ever one of the fixed queries above, with nothing from outside in it
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100", Justification = "Only the constant queries in this file")]
    static List<object[]> Rows(NpgsqlConnection db, string sql)
    {
        var all = new List<object[]>();
        using (var ask = new NpgsqlCommand(sql, db))
        using (var r = ask.ExecuteReader())
            while (r.Read()) { var row = new object[r.FieldCount]; for (int i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i); all.Add(row); }
        return all;
    }
    // A table ORBIT may not be allowed to read yet: null instead of failing the whole read
    static List<object[]> Maybe(NpgsqlConnection db, string sql)
    {
        try { return Rows(db, sql); }
        catch (PostgresException e) when (NotYet(e.SqlState)) { return null; }
    }
    // No permission (42501), no such table (42P01), or no such column (42703): something SAMSync's side hasn't added yet, such as db/016's people lists.
    // Anything else is a real fault, and fails the read
    public static bool NotYet(string sqlState) { return sqlState == "42501" || sqlState == "42P01" || sqlState == "42703"; }

    // SAMSync's rows as ORBIT's customers. profiles and projects are null when ORBIT can't read them yet. Separate from the database, so the tests can check it
    public static Dictionary<string, object> Build(List<object[]> accounts, List<object[]> contacts, List<object[]> products, List<object[]> ids, List<object[]> renewals,
        List<object[]> profiles, List<object[]> projects, DateTime now, List<object[]> users = null, List<object[]> cases = null,
        List<object[]> primaries = null, List<object[]> contactTimes = null, List<object[]> hot = null, List<object[]> caseSites = null,
        List<object[]> cjts = null, List<object[]> localAm = null, List<object[]> analysts = null, List<object[]> caseIssues = null, List<object[]> connected = null, List<object[]> asked = null,
        List<object[]> vendorLinks = null, JourneyRows journey = null, List<object[]> recent = null, List<object[]> sow = null, DriverRows drivers = null, List<object[]> alerts = null, RiskRows risk = null,
        List<object[]> otherPlatforms = null)
    {
        var J = journey ?? new JourneyRows();
        Func<object, string> s = o => (Convert.ToString(o, CultureInfo.InvariantCulture) ?? "").Trim();
        Func<object, bool> yes = o => o is bool && (bool)o;
        Func<List<object[]>, IEnumerable<object[]>> named = rows => (rows ?? new List<object[]>()).Where(r => s(r[0]) != "");
        Func<object, string> day = o => o is DateTime ? ((DateTime)o).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : o is DateOnly ? ((DateOnly)o).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        Func<List<object[]>, ILookup<string, object[]>> by = rows => (rows ?? new List<object[]>()).ToLookup(r => s(r[0]));
        var con = by(contacts); var prod = by(products); var id = by(ids); var ren = by(renewals); var prof = by(profiles); var proj = by(projects); var live = by(connected); var others = by(otherPlatforms); var askedBy = by(asked); var sowBy = by(sow);
        string today = OrbitStore.UkDay(now);
        Func<object, string> when = o => o is DateTime ? ((DateTime)o).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : o is DateTimeOffset ? ((DateTimeOffset)o).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : "";
        // Each open case as ORBIT shows it. Vendor cases are found by their number, which is what a ServiceNow case gives as its customer reference
        var issueOf = named(caseIssues).Where(r => s(r[1]) != "").GroupBy(r => s(r[0])).ToDictionary(g => g.Key, g => s(g.First()[1])); var byItself = new HashSet<string>(named(caseIssues).Where(r => r.Length > 2 && yes(r[2])).Select(r => s(r[0])));
        Func<object[], Dictionary<string, object>> kase = r => new Dictionary<string, object> { { "id", s(r[1]) }, { "number", s(r[2]) }, { "title", s(r[3]) }, { "state", s(r[4]) },
            { "priority", s(r[5]) }, { "opened", when(r[6]) }, { "updated", when(r[7]) }, { "who", s(r[8]) }, { "vendor", yes(r[9]) }, { "vname", s(r[10]) }, { "ref", s(r[11]) }, { "src", s(r[12]) }, { "hot", yes(r[13]) },
            { "url", yes(r[9]) || r.Length < 15 ? "" : CaseUrl(caseSites, s(r[14])) }, { "issue", issueOf.TryGetValue(s(r[1]), out var issue) ? issue : "" }, { "auto", byItself.Contains(s(r[1])) }, { "via", r.Length < 17 ? "" : s(r[15]) }, { "group", r.Length < 17 ? "" : s(r[16]) } };
        var open = (cases ?? new List<object[]>()).Where(r => s(r[2]) != "").ToList();
        var vendorByNumber = open.Where(r => yes(r[9])).GroupBy(r => s(r[2]), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var vendorById = open.Where(r => yes(r[9])).GroupBy(r => s(r[1])).ToDictionary(g => g.Key, g => g.First());
        var linkedByHand = (vendorLinks ?? new List<object[]>()).ToLookup(r => s(r[1]), r => s(r[0]));
        // A customer case's open vendor cases (issue #484): the ones its Vendor Reference gives, then any linked to it by hand in Sync
        Func<Dictionary<string, object>, List<object[]>> vendorsOf = k => VendorRef.Matches((string)k["ref"]).Cast<Match>().Select(m => m.Value).Where(vendorByNumber.ContainsKey).Select(x => vendorByNumber[x])
            .Concat(linkedByHand[(string)k["id"]].Where(vendorById.ContainsKey).Select(x => vendorById[x])).GroupBy(r => s(r[1])).Select(g => g.First()).ToList();
        var caseBy = open.Where(r => s(r[0]) != "").ToLookup(r => s(r[0]));
        var primaryOf = (primaries ?? new List<object[]>()).Where(r => s(r[1]) != "").GroupBy(r => s(r[0])).ToDictionary(g => g.Key, g => s(g.First()[1]));
        var snChanged = (contactTimes ?? new List<object[]>()).Where(r => s(r[0]) != "" && r[1] is DateTime).GroupBy(r => s(r[0])).ToDictionary(g => g.Key, g => (DateTime)g.First()[1]);
        var hotBy = by(hot);
        var cjtBy = by(cjts); var amByHand = new HashSet<string>((localAm ?? new List<object[]>()).Select(r => s(r[0])));
        // When a contact last changed: ServiceNow's time when the sync has it, otherwise when SAMSync last saved them
        Func<object[], DateTime> changed = r => { DateTime t; return r.Length > 5 && snChanged.TryGetValue(s(r[5]), out t) ? t : r.Length > 6 && r[6] is DateTime ? (DateTime)r[6] : DateTime.MinValue; };

        var stepsOf = by(J.Steps); var noteOf = by(J.Notes); var meets = by(J.Meetings); var deals = by(J.Deals); var spoken = by(J.Spoken); var keptBy = by(J.Kept); var tickets = by(J.Tickets); var promises = by(J.Promises);
        var noticeOf = (J.Services ?? new List<object[]>()).ToDictionary(r => s(r[0]), r => r);
        Func<object, string> web = o => { Uri u; return Uri.TryCreate(s(o), UriKind.Absolute, out u) && u.Scheme == "https" ? u.AbsoluteUri : ""; };
        Func<object, DateTime?> date = o => { DateTime d; return DateTime.TryParseExact(day(o), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null; };
        // The last day they can decide, worked out from the service they're on, so ORBIT and Sync always say the same day (NoticeDays.cs)
        Func<object[], string> decideBy = r => { object[] v; var end = date(r[3]); return end == null || !noticeOf.TryGetValue(s(r[4]), out v) ? "" : day(NoticeDays.LastDay(end.Value, v[4] as int?, s(v[5]))); };
        // One project, with what its consultant is doing: every step, who has it, when it should finish, what it's stuck on and the last note
        Func<object[], Dictionary<string, object>> project = r =>
        {
            var p = new Dictionary<string, object> { { "name", s(r[1]) }, { "status", s(r[2]) }, { "work", s(r[3]) }, { "who", s(r[4]) }, { "open", !Closed.Contains(s(r[2])) } };
            if (r.Length < 10) return p;
            string at = s(r[5]); p["id"] = at; p["booked"] = s(r[6]); p["due"] = s(r[7]); p["wait"] = s(r[8]); p["finished"] = s(r[9]); p["cjt"] = r.Length > 10 ? s(r[10]) : "";
            bool open = (bool)p["open"];
            if (open && r.Length > 16) { p["whoGone"] = Gone(r[13], r[14], "tech", ""); p["cjtGone"] = Gone(r[15], r[16], "cjt"); }
            if (open && r.Length > 12 && J.Steps != null) p["time"] = TimeOf(s(r[12]) == "true", Hours(r[11]) ?? 0, stepsOf[at]);
            if (J.Steps != null) p["steps"] = stepsOf[at].Select(t => new Dictionary<string, object> { { "name", s(t[1]) }, { "done", Closed.Contains(s(t[2])) }, { "now", s(t[2]) == "In Progress" || s(t[2]) == "InProgress" }, { "who", s(t[3]) }, { "day", s(t[4]) }, { "on", t.Length > 5 && Closed.Contains(s(t[2])) ? s(t[5]) : "" } }).ToList();
            var note = noteOf[at].FirstOrDefault(); if (note != null) p["note"] = new Dictionary<string, object> { { "text", s(note[1]) }, { "at", when(note[2]) }, { "who", s(note[3]) } };
            return p;
        };

        var productOf = (drivers?.Products ?? new List<object[]>()).GroupBy(r => s(r[0])).ToDictionary(g => g.Key, g => g.Select(r => s(r[1])).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).First());
        var spikes = SpikeRule(drivers?.Spikes?.FirstOrDefault()?[0] as string);
        var signs = SignRule(drivers?.Spikes?.FirstOrDefault()?[0] as string);
        var touchedBy = by(risk?.Touched); var championBy = by(risk?.Champions); var knownBy = by(risk?.Known);
        var list = new List<object>();
        foreach (var a in accounts.Where(r => s(r[1]) != "").OrderBy(r => s(r[1]), StringComparer.OrdinalIgnoreCase))
        {
            string key = s(a[0]);
            var c = new Dictionary<string, object> { { "id", key }, { "n", s(a[1]) }, { "sn", s(a[2]) }, { "am", s(a[3]) }, { "active", yes(a[4]) && !yes(a[5]) }, { "lapsed", yes(a[5]) }, { "amLocal", amByHand.Contains(key) } };
            var cjt = cjtBy[key].FirstOrDefault(); if (cjt != null) c["cjt"] = s(cjt[1]);
            // Main contact: ServiceNow's primary contact for the account, otherwise the one SAMSync has as lead. Backup: the most recently changed of the rest,
            // so there's someone else to try. Then everyone else, as SAMSync lists them. Each is [name, job, main?, from ServiceNow?, backup?]
            // KEEP IN STEP with backend/SamSync.Api/Data/ContactRoles.cs, which picks the same two for SAMSync's account page
            var people = con[key].Where(r => s(r[1]) != "").ToList();
            string primary; primaryOf.TryGetValue(key, out primary);
            var main = !string.IsNullOrEmpty(primary) ? people.FirstOrDefault(r => r.Length > 5 && s(r[5]) == primary) : null;
            if (main == null) main = people.FirstOrDefault(r => yes(r[3]));
            var backup = main == null ? null : people.Where(r => r != main).OrderByDescending(changed).ThenBy(r => s(r[1]), StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            var ordered = new[] { main, backup }.Where(r => r != null).Concat(people.Where(r => r != main && r != backup));
            c["contacts"] = ordered.Take(20).Select(r => new object[] { s(r[1]), s(r[2]), r == main, r.Length > 4 && yes(r[4]), r == backup }).ToList();
            var products_ = prod[key].Select(r => s(r[1])).Where(x => x != "").Distinct().ToList();
            var idTypes = id[key].Select(r => s(r[1])).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            c["products"] = products_; c["ids"] = idTypes;
            var p = prof[key].FirstOrDefault();
            var plats = products_.Concat(idTypes).Concat(live[key].Select(r => s(r[1]))).Concat(p == null ? new string[0] : new[] { s(p[2]) })
                .Concat(others[key].Select(r => s(r[1]))).Select(Platform).Where(x => x != null).Distinct().OrderBy(x => Array.IndexOf(Order, x)).ToList();
            c["plats"] = plats;
            // The next renewal: the soonest one still to come, otherwise the date on their profile
            string next = ren[key].Select(r => day(r[1])).Where(x => x != "" && string.CompareOrdinal(x, today) >= 0).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
            if (next == null && p != null && day(p[4]) != "") next = day(p[4]);
            c["renews"] = next ?? "";
            if (p != null)
            {
                c["type"] = s(p[1]); c["devices"] = p[3] is int ? (int)p[3] : 0; c["managed"] = yes(p[5]);
                c["intel"] = s(p[6]); c["support"] = s(p[7]); c["l3"] = s(p[8]); c["itxm"] = s(p[9]);
                // HOT, as SAMSync has it: its level (Red, Amber or Green; none counts as Red, as SAMSync shows it), since when and why
                if (p.Length > 11 && yes(p[10]))
                {
                    var spell = hotBy[key].FirstOrDefault();
                    c["hot"] = new Dictionary<string, object> { { "level", s(p[11]) == "" ? "Red" : s(p[11]) }, { "since", spell == null ? "" : when(spell[1]) }, { "why", spell == null ? "" : s(spell[2]) } };
                }
            }
            if (projects != null)
                c["projects"] = proj[key].Take(10).Select(project).ToList();
            // Left out altogether until ORBIT can read them, so the page never says somebody has no SOW when it doesn't know
            if (sow != null)
                c["sow"] = sowBy[key].GroupBy(r => s(r[1])).Take(10).Select(g => new Dictionary<string, object> { { "id", g.Key }, { "name", s(g.First()[2]) }, { "ref", s(g.First()[3]) }, { "lines", g.Take(200).Select(r =>
                    new Dictionary<string, object> { { "kind", s(r[4]) }, { "type", s(r[5]) }, { "item", s(r[6]) }, { "n", r[7] is int ? r[7] : null }, { "why", s(r[8]) }, { "on", s(r[9]) }, { "by", s(r[10]) } }).ToList() } }).ToList();
            // Customer Journey. Left out altogether until db/118 has run, so the pages can say so instead of looking empty
            if (J.Meetings != null) c["meets"] = meets[key].Take(40).Select(r => new Dictionary<string, object> { { "id", s(r[1]) }, { "title", s(r[2]) }, { "kind", s(r[3]) }, { "status", s(r[4]) }, { "day", s(r[5]) }, { "time", s(r[6]) }, { "mins", r[7] is int ? (int)r[7] : 0 }, { "who", s(r[8]) }, { "people", s(r[9]) }, { "note", s(r[10]) }, { "join", web(r[11]) }, { "at", s(r[12]) } }).ToList();
            if (J.Deals != null) c["deals"] = deals[key].Take(12).Select(r => new Dictionary<string, object> { { "id", s(r[1]) }, { "start", day(r[2]) }, { "end", day(r[3]) }, { "svc", s(r[4]) }, { "by", decideBy(r) }, { "told", day(r[5]) }, { "toldBy", s(r[6]) }, { "answer", s(r[7]) }, { "answered", day(r[8]) }, { "at", s(r[9]) } }).ToList();
            if (J.Spoken != null) c["spoke"] = spoken[key].Select(r => new Dictionary<string, object> { { "id", s(r[1]) }, { "kind", s(r[2]) }, { "day", s(r[3]) }, { "people", s(r[4]) }, { "summary", s(r[5]) }, { "outcome", s(r[6]) }, { "next", s(r[7]) }, { "nextWho", s(r[8]) }, { "done", yes(r[9]) }, { "who", s(r[10]) } }).ToList();
            if (J.Kept != null) c["kept"] = keptBy[key].ToDictionary(r => s(r[1]), r => (object)s(r[2]));
            if (J.Tickets != null) { var t = tickets[key].FirstOrDefault(); c["tix"] = t == null ? new object[] { 0, 0 } : new object[] { t[1], t[2] }; }
            c["queue"] = QueueUrl(caseSites, s(a[2]));
            if (cases != null)
            {
                var mine = caseBy[key].Take(60).ToList();
                var sn = mine.Where(r => !yes(r[9])).Select(kase).ToList();
                // Their vendor cases: those on their account, and those their ServiceNow cases point to or are linked to
                var vendorsBy = sn.ToDictionary(k => (string)k["id"], vendorsOf);
                var vendor = mine.Where(r => yes(r[9])).Concat(vendorsBy.Values.SelectMany(v => v)).GroupBy(r => s(r[1])).Select(g => kase(g.First())).ToList();
                foreach (var k in sn)
                {
                    var v = vendorsBy[(string)k["id"]];
                    k["refId"] = v.Count > 0 ? s(v[0][1]) : "";
                    k["vlinks"] = v.Select(r => new Dictionary<string, object> { { "id", s(r[1]) }, { "number", s(r[2]) } }).ToList();
                }
                // Each vendor case says which of their ServiceNow cases it's for
                foreach (var v in vendor)
                    v["for"] = sn.Where(k => vendorsBy[(string)k["id"]].Any(r => s(r[1]) == (string)v["id"])).Select(k => new Dictionary<string, object> { { "id", k["id"] }, { "number", k["number"] }, { "url", k["url"] } }).ToList();
                c["cases"] = sn; c["vcases"] = vendor;
            }
            // Account-level facts only: when anything was last logged, and when a champion was last active. No names. KnownFactors: what's been marked as known
            if (risk != null)
                c["risk"] = new Dictionary<string, object> { { "last", risk.Touched == null ? null : touchedBy[key].Select(r => s(r[1])).FirstOrDefault() ?? "" },
                    { "champion", championBy[key].Select(r => s(r[1])).FirstOrDefault() ?? "" }, { "quietDays", signs.Quiet }, { "championDays", signs.Champion }, { "scoreDrop", signs.Drop },
                    { "known", knownBy[key].Select(r => new object[] { s(r[1]), s(r[2]) }).ToList() } };
            var changes = (alerts ?? new List<object[]>()).Where(r => s(r[0]) == key).Select(r => new Dictionary<string, object> { { "id", s(r[1]) }, { "metric", s(r[2]) }, { "source", s(r[3]) }, { "value", r[4] }, { "usual", r[5] }, { "day", s(r[6]) } }).ToList();
            if (changes.Count > 0) c["alerts"] = changes;
            if (drivers != null && drivers.Cases != null) c["drivers"] = Drivers(drivers.Cases.Where(r => s(r[0]) == key), productOf, spikes, today, caseSites);
            if (asked != null) c["asked"] = askedBy[key].Where(r => s(r[1]) != "").Select(r => new Dictionary<string, object> { { "issue", s(r[1]) }, { "at", when(r[2]) }, { "auto", yes(r[3]) } }).ToList();
            list.Add(c);
        }
        return new Dictionary<string, object> { { "at", now.ToString("o", CultureInfo.InvariantCulture) }, { "ok", true }, { "error", "" },
            { "access", new Dictionary<string, object> { { "profiles", profiles != null }, { "projects", projects != null }, { "cases", cases != null }, { "asked", asked != null }, { "steps", J.Steps != null }, { "journey", J.Services != null && J.Meetings != null && J.Deals != null && J.Spoken != null && J.Kept != null } } }, { "customers", list },
            // Null until ORBIT can read them, so the page says so instead of saying nothing came in
            { "recent", recent == null ? null : named(recent).Select(r => new Dictionary<string, object> { { "c", s(r[0]) }, { "number", s(r[1]) }, { "title", s(r[2]) }, { "day", s(r[3]) }, { "done", s(r[4]) }, { "via", s(r[5]) }, { "who", s(r[6]) }, { "url", CaseUrl(caseSites, s(r[7])) } }).ToList() },
            { "services", (J.Services ?? new List<object[]>()).Select(r => new Dictionary<string, object> { { "id", s(r[0]) }, { "name", s(r[1]) }, { "plat", s(r[2]) }, { "silent", s(r[3]) }, { "amount", r[4] as int? }, { "unit", s(r[5]) }, { "reviews", r[6] is int ? (int)r[6] : 0 }, { "calls", r[7] is int ? (int)r[7] : 0 },
                { "promises", promises[s(r[0])].Select(p => new Dictionary<string, object> { { "id", s(p[1]) }, { "what", s(p[2]) }, { "team", s(p[3]) }, { "every", p[4] is int ? (int)p[4] : 0 }, { "counts", s(p[5]) } }).ToList() } }).ToList() },
            { "consultants", named(users).Where(r => s(r[1]) == "Consultant" || s(r[1]) == "Lead").Select(r => new object[] { s(r[0]), s(r[2]) }).ToList() },
            { "people", named(users).Select(r => new object[] { s(r[0]), s(r[2]) }).ToList() }, { "analysts", named(analysts).Select(r => s(r[0])).ToList() } };
    }

    // Sync's spike settings (Admin console): a percentage of the 90-day monthly average, and a minimum count. KEEP IN STEP: HealthScoreSettings.cs
    static (int Percent, int Min) SpikeRule(string json)
    {
        try
        {
            using (var doc = JsonDocument.Parse(json ?? "{}"))
            {
                Func<string, int, int, int, int> read = (name, low, high, usual) => doc.RootElement.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) && n >= low && n <= high ? n : usual;
                return (read("spikePercent", 100, 1000, 150), read("spikeMinCases", 1, 100, 3));
            }
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) { return (150, 3); }
    }

    // The other warning-sign settings the risk signals use (days with no activity, days a champion is quiet, score points down). KEEP IN STEP: HealthScoreSettings.cs
    static (int Quiet, int Champion, int Drop) SignRule(string json)
    {
        try
        {
            using (var doc = JsonDocument.Parse(json ?? "{}"))
            {
                Func<string, int, int, int> read = (name, high, usual) => doc.RootElement.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) && n >= 1 && n <= high ? n : usual;
                return (read("noContactDays", 730, 60), read("championQuietDays", 730, 90), read("scoreDropPoints", 100, 5));
            }
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException) { return (60, 90, 5); }
    }

    // What is driving one customer's cases: this month so far against the average month of the 90 days before, by category and product, with this month's cases.
    // KEEP IN STEP with Sync's Case drivers (CaseAnalytics.Drivers and AccountHealthRules.IsSpike)
    static Dictionary<string, object> Drivers(IEnumerable<object[]> rows, Dictionary<string, string> productOf, (int Percent, int Min) spikes, string today, List<object[]> caseSites)
    {
        Func<object, string> s = o => (Convert.ToString(o, CultureInfo.InvariantCulture) ?? "").Trim();
        string start = today.Substring(0, 8) + "01";
        string from = DateTime.ParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(-90).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // each row: account, id, number, title, category, day opened, vendor?, ServiceNow id
        var recent = rows.Where(r => string.CompareOrdinal(s(r[5]), from) >= 0 && string.CompareOrdinal(s(r[5]), today) <= 0).ToList();
        Func<object[], bool> thisMonth = r => string.CompareOrdinal(s(r[5]), start) >= 0;
        Func<int, double, bool> spike = (n, usual) => n >= spikes.Min && n * 100.0 >= usual * spikes.Percent;
        Func<string, Func<object[], string>, IEnumerable<Dictionary<string, object>>> by = (kind, name) => recent.Where(r => name(r) != "")
            .GroupBy(name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Name = g.Key, Now = g.Where(thisMonth).ToList(), Usual = g.Count(r => !thisMonth(r)) / 3.0 })
            .Where(g => spike(g.Now.Count, g.Usual) || g.Now.Count != g.Usual)
            // Every spike, then the biggest changes either way
            .OrderByDescending(g => spike(g.Now.Count, g.Usual)).ThenByDescending(g => Math.Abs(g.Now.Count - g.Usual)).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .Where((g, i) => spike(g.Now.Count, g.Usual) || i < 5)
            .Select(g => new Dictionary<string, object> { { "kind", kind }, { "name", g.Name }, { "now", g.Now.Count }, { "avg", g.Usual }, { "spike", spike(g.Now.Count, g.Usual) },
                { "cases", g.Now.Select(r => new Dictionary<string, object> { { "id", s(r[1]) }, { "number", s(r[2]) }, { "title", s(r[3]) },
                    { "url", r[6] is bool && (bool)r[6] ? "" : CaseUrl(caseSites, s(r[7])) } }).ToList() } });
        int count = recent.Count(thisMonth); double average = (recent.Count - count) / 3.0;
        return new Dictionary<string, object> { { "month", start.Substring(0, 7) }, { "now", count }, { "avg", average }, { "spike", spike(count, average) }, { "percent", spikes.Percent }, { "min", spikes.Min },
            { "rows", by("Category", r => s(r[4]) == "" ? "Uncategorised" : s(r[4])).Concat(by("Product", r => productOf.TryGetValue(s(r[1]), out var p) ? p : "")).ToList() } };
    }

    // The year for Team Day (what's in it: SamSyncFeed.cs). Separate from the database, so the tests can check it
    public static Dictionary<string, object> BuildYear(List<object[]> cases, List<object[]> projects, DateTime now, List<object[]> orbit = null)
    {
        Func<object, string> s = o => (Convert.ToString(o, CultureInfo.InvariantCulture) ?? "").Trim();
        // Only implementations bring a customer on board. SAMSync's other kinds are Healthcheck, Migration, Scoping and Upgrade (Consultancy type in bulkFields.ts), and a new project starts as a Healthcheck until somebody changes it
        var real = (projects ?? new List<object[]>()).Where(r => s(r[1]) != "" && s(r[3]).Equals("Implementation", StringComparison.OrdinalIgnoreCase) && !s(r[6]).StartsWith("cancel", StringComparison.OrdinalIgnoreCase)).GroupBy(r => s(r[0])).ToList();
        // One project with no date is enough: it may have been their first
        var known = real.Where(g => g.All(r => s(r[5]) != "")).Select(g => g.OrderBy(r => s(r[5]), StringComparer.Ordinal).First()).ToList();
        string since = now.AddMonths(-13).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new Dictionary<string, object> {
            { "cases", cases == null ? null : cases.Where(r => s(r[1]) != "").Select(r => new object[] { s(r[0]), s(r[1]), s(r[2]) }).ToList() },
            { "projects", projects == null ? null : known.Where(r => string.CompareOrdinal(s(r[5]), since) >= 0).OrderBy(r => s(r[5]), StringComparer.Ordinal).Select(r => new object[] { s(r[1]), s(r[2]), s(r[3]), s(r[4]), s(r[5]), Closed.Contains(s(r[6])) }).ToList() },
            { "orbit", orbit == null ? null : orbit.Where(r => s(r[0]) != "" && s(r[2]) != "" && s(r[4]) != "").GroupBy(r => s(r[0])).Select(g => g.First().Select(s).ToArray()).ToList() },
            { "withProjects", projects == null ? -1 : real.Count }, { "undated", real.Count - known.Count } };
    }

    // Why a project's consultant or CJT needs replacing: "", "Left" or "Moved team". left is null when nobody is on it.
    // KEEP IN STEP with ProjectTime.ReplaceReason and TeamWork in backend/SamSyncOrbit.SharedData: a team nobody lists can be a consultant, not a CJT
    static string Gone(object left, object team, params string[] teams)
        => !(left is bool) ? "" : (bool)left ? "Left" : teams.Contains(OrbitStore.TeamOf(Convert.ToString(team, CultureInfo.InvariantCulture))) ? "" : "Moved team";

    static decimal? Hours(object o) { decimal d; return decimal.TryParse(Convert.ToString(o, CultureInfo.InvariantCulture), NumberStyles.Number, CultureInfo.InvariantCulture, out d) ? d : (decimal?)null; }

    // An open project's time, as Sync works it out. KEEP IN STEP with ProjectTime.Summary in backend/SamSyncOrbit.SharedData.
    // A step row: [2] its status, [6] planned hours, [7] hours taken or null
    static Dictionary<string, object> TimeOf(bool sowLed, decimal hours, IEnumerable<object[]> steps)
    {
        var tasks = steps.Select(t => new { Done = Convert.ToString(t[2], CultureInfo.InvariantCulture) == "Completed", Planned = t.Length > 7 ? Hours(t[6]) ?? 0 : 0, Taken = t.Length > 7 ? Hours(t[7]) : null }).ToList();
        decimal budget = sowLed ? tasks.Sum(t => t.Planned) : hours;
        var measured = tasks.Where(t => t.Done && t.Planned > 0 && t.Taken != null).ToList();
        decimal pace = measured.Count < 2 ? 1 : Math.Min(3, Math.Max(1, measured.Sum(t => t.Taken.Value) / measured.Sum(t => t.Planned)));
        decimal used = tasks.Sum(t => t.Taken ?? 0);
        decimal forecast = used + tasks.Sum(t => t.Done ? t.Taken == null ? t.Planned : 0 : Math.Max(t.Planned * pace - (t.Taken ?? 0), 0));
        string state = budget == 0 || tasks.All(t => t.Taken == null) ? "" : used > budget ? "Over" : forecast > budget * 1.1m ? "AtRisk" : "OnTrack";
        return new Dictionary<string, object> { { "budget", budget }, { "used", used }, { "forecast", Math.Round(forecast, 2) }, { "state", state } };
    }

    static readonly HashSet<string> Closed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Completed", "Closed", "Cancelled", "Canceled", "Signed off" };
    // ORBIT's platforms, in the order its pages show them. KEEP IN STEP with PLAT in web/northstar/shared/platforms.js
    static readonly string[] Order = { "Snow Atlas", "SLM / SPE", "Flexera One", "IT Visibility", "Flexera CCO", "Xensam", "Aternity", "Zluri" };
    // What Sync calls ORBIT's platforms in a customer's list (samsync.account_platforms); IT Visibility and Flexera CCO are only products there. KEEP IN STEP with AccountFieldOptions.Platforms
    public static readonly Dictionary<string, string> InSync = new Dictionary<string, string> { { "Snow Atlas", "Snow Atlas" }, { "SLM / SPE", "SLM" }, { "Flexera One", "Flexera One" }, { "Xensam", "Xensam" }, { "Aternity", "Dex" }, { "Zluri", "Zluri" } };
    // Which of ORBIT's platforms a SAMSync product, platform name, ID type or connection type (SnowSLM, FlexeraOne) means. Null for anything else, such as a connector
    public static string Platform(string what)
    {
        string w = (what ?? "").ToLowerInvariant();
        if (w.Contains("atlas")) return "Snow Atlas";
        if (w.Contains("license manager") || w.Contains("snow_slm") || w.Contains("snow slm") || w == "snowslm" || w == "slm" || w.StartsWith("slm ") || w == "spe" || w.Contains("(spe)")) return "SLM / SPE";
        if (w.Contains("xensam")) return "Xensam";
        if (w.Contains("aternity") || w == "dex") return "Aternity";
        if (w.Contains("zluri")) return "Zluri";
        if (w.Contains("it visibility") || w == "itv") return "IT Visibility";
        if (w.Contains("cloud cost") || w == "cco" || w == "flexeracco" || w.EndsWith(" cco")) return "Flexera CCO";
        if (w.Contains("flexera one") || w == "flexeraone" || w.StartsWith("flexera_")) return "Flexera One";
        return null;
    }
}
