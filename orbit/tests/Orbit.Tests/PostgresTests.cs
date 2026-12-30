// Checks ORBIT next to SAMSync: the shared sign-in, and saving in the shared PostgreSQL database. Needs a real PostgreSQL to talk to, for testing only:
//   $env:ORBIT_TEST_PG = 'Host=localhost;Port=5433;Username=postgres'
// Without that setting they fail and say how to start one (../scripts/test-env.ps1). They make their own database with a random name, and delete it afterwards. Never point this at a shared one
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using static Program;

static class PostgresTests
{
    // KEEP IN STEP with db/001, 002, 004, 032 and 040 in SAMSync's repository. Only the parts ORBIT uses
    const string Tables = @"CREATE EXTENSION IF NOT EXISTS citext; CREATE SCHEMA shared; CREATE SCHEMA orbit;
CREATE TABLE shared.users (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), entra_oid uuid UNIQUE, full_name text NOT NULL, email citext NOT NULL UNIQUE, app_role text NOT NULL DEFAULT 'ReadOnly', team_name text, is_active boolean NOT NULL DEFAULT true, updated_at timestamptz NOT NULL DEFAULT now(), archived_at timestamptz, session_version integer NOT NULL DEFAULT 0);
CREATE TABLE shared.local_credentials (user_id uuid PRIMARY KEY REFERENCES shared.users(id) ON DELETE CASCADE, password_hash text NOT NULL, must_change_password boolean NOT NULL DEFAULT true, failed_attempts integer NOT NULL DEFAULT 0, locked_until timestamptz, last_login_at timestamptz, password_updated_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now());
CREATE TABLE shared.audit_log (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), actor_user_id uuid REFERENCES shared.users(id), source_app text NOT NULL CHECK (source_app IN ('samsync', 'orbit', 'automation', 'notification')), action text NOT NULL, entity_schema text NOT NULL, entity_table text NOT NULL, entity_id uuid, diff_json jsonb NOT NULL DEFAULT '{}'::jsonb, occurred_at timestamptz NOT NULL DEFAULT now());
CREATE TABLE orbit.configurations (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), config_key text NOT NULL, environment_stage text NOT NULL DEFAULT 'Production' CHECK (environment_stage IN ('Staging', 'Production')), is_active boolean NOT NULL DEFAULT true, value_json jsonb NOT NULL DEFAULT '{}'::jsonb, updated_by_user_id uuid REFERENCES shared.users(id), updated_at timestamptz NOT NULL DEFAULT now(), UNIQUE (config_key, environment_stage));
INSERT INTO orbit.configurations (config_key, value_json) VALUES ('orbit.engagement', '{""old"": ""orbit""}');
CREATE TABLE shared.app_settings (key text PRIMARY KEY, value text NOT NULL, updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid REFERENCES shared.users(id));
INSERT INTO shared.app_settings (key, value) VALUES ('data_mode', 'live');";

    // What SAMSync puts in its cookie (SessionTokenPayload), so both are checked against the real shape
    sealed record Theirs(Guid UserId, string Email, long ExpiresAtUnix, bool RememberMe = false, Guid? ImpersonatingUserId = null, Guid? ImpersonationSessionId = null, int SessionVersion = 0);

    static readonly string signingKey = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), pw = "T-" + Guid.NewGuid().ToString("N");
    static readonly HttpClient http = new HttpClient(new HttpClientHandler { UseCookies = false, CheckCertificateRevocationList = true });
    static string at, raw, cookie, setCookie;
    static int asked;

    static Answer Ask(string withCookie, params object[] pairs)
    {
        using (var ask = new HttpRequestMessage(HttpMethod.Post, at + "/api") { Content = new StringContent(Json.Write(With(pairs)), Encoding.UTF8, "application/json") })
        {
            if (withCookie != null) ask.Headers.TryAddWithoutValidation("Cookie", "samsync_session=" + withCookie);
            ask.Headers.Add("X-Forwarded-For", "203.0." + (++asked / 250) + "." + (asked % 250 + 1));   // a new address each time, so these don't meet the sign-in limit
            using (var r = http.Send(ask))
            {
                IEnumerable<string> set; setCookie = r.Headers.TryGetValues("Set-Cookie", out set) ? set.First() : ""; cookie = Regex.Match(setCookie, "samsync_session=([^;]*)").Groups[1].Value;
                using (var s = new StreamReader(r.Content.ReadAsStream())) raw = s.ReadToEnd();
                return new Answer(raw);
            }
        }
    }
    static Answer SignIn(string email, string pass) { return Ask(null, "op", "signin", "email", email, "pass", pass); }

    // As SAMSync signs it: a key derived for session cookies (TokenKeys). legacy: signed with the key itself, as before
    static string Bake(Theirs t, string key, bool legacy = false)
    {
        Func<byte[], string> b64 = b => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string body = b64(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(t)));
        return body + "." + b64(HMACSHA256.HashData(legacy ? Encoding.UTF8.GetBytes(key) : HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(key), 32, info: Encoding.UTF8.GetBytes("samsync:session:v1")), Encoding.UTF8.GetBytes(body)));
    }

    public static void Run()
    {
        string server = Environment.GetEnvironmentVariable("ORBIT_TEST_PG");
        if (string.IsNullOrWhiteSpace(server)) { Section("PostgreSQL"); Check("ORBIT_TEST_PG names a throwaway PostgreSQL to test with. Run ./scripts/test-env.ps1 from the repository root to start one and set it", false); return; }
        string name = "orbit_test_" + Guid.NewGuid().ToString("N"), login = name + "_app";
        using (var all = NpgsqlDataSource.Create(server))
        {
            Do(all, "CREATE DATABASE " + name); Do(all, "CREATE ROLE " + login + " LOGIN PASSWORD '" + signingKey + "'");
            string asOwner = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString, asOrbit = new NpgsqlConnectionStringBuilder(server) { Database = name, Username = login, Password = signingKey }.ConnectionString;
            try
            {
                using (var owner = NpgsqlDataSource.Create(asOwner))
                {
                    Do(owner, Tables);
                    // The least ORBIT can work with. Give its real login this and no more
                    Do(owner, "GRANT USAGE ON SCHEMA shared, orbit TO " + login + "; GRANT SELECT, UPDATE (session_version) ON shared.users TO " + login + "; GRANT SELECT, UPDATE ON shared.local_credentials TO " + login + "; GRANT INSERT ON shared.audit_log TO " + login + "; GRANT SELECT, INSERT, UPDATE ON orbit.configurations TO " + login + "; GRANT SELECT ON shared.app_settings TO " + login);
                    Modes(owner, asOrbit);
                    Saving(owner, asOrbit); Everything(owner, asOrbit); Stored(owner, asOrbit, login); Papers(owner, asOrbit, login); Unsent(owner, asOrbit, login); Drift(owner, asOrbit); Surveys(owner, asOrbit); Sources(owner, asOrbit, login); Moved(owner, asOrbit); Scored(owner, asOrbit, login); Platforms(owner, asOrbit, login); Journeys(owner, asOrbit); Jobs(owner, asOrbit);
                }
            }
            finally { NpgsqlConnection.ClearAllPools(); Do(all, "DROP DATABASE " + name + " WITH (FORCE)"); Do(all, "DROP ROLE " + login); }
        }
    }

    // Issue #140: the admin console's live/demo switch. Unreadable, unknown, or demo with no demo database: ORBIT shows nothing
    static void Modes(NpgsqlDataSource owner, string asOrbit)
    {
        Section("The live / demo data switch");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            var mode = new DataMode(orbit, TimeSpan.Zero);
            Check("it reads live from the live database", mode.Now() == DataMode.Live);
            Do(owner, "UPDATE shared.app_settings SET value = 'demo'"); Check("and demo when the admin console says so", mode.Now() == DataMode.Demo);
            Do(owner, "UPDATE shared.app_settings SET value = 'staging'"); Check("anything else counts as not knowing", mode.Now() == null);
            Do(owner, "DELETE FROM shared.app_settings"); Check("as does no setting at all", mode.Now() == null);
            Do(owner, "INSERT INTO shared.app_settings (key, value) VALUES ('data_mode', 'demo')");
        }
        var s = With("ORBIT_SIGNIN", "samsync", "ConnectionStrings__Default", asOrbit, "AUTH_SIGNING_KEY", signingKey);
        WebTests.Open(s, () =>
        {
            using (var r = http.Send(new HttpRequestMessage(HttpMethod.Post, WebTests.Address + "/api") { Content = new StringContent("{\"op\":\"status\"}", Encoding.UTF8, "application/json") }))
            {
                string body = r.Content.ReadAsStringAsync().Result;
                Check("demo with no demo database shows nothing, and never falls back to live", body.Contains("showing neither") && r.Headers.TryGetValues(OrbitWeb.DataModeHeader, out var said) && said.Single() == "demo");
            }
        });
        Do(owner, "UPDATE shared.app_settings SET value = 'live'");
        // Issue #784: a page still showing demo mustn't save into live
        WebTests.Open(s, () =>
        {
            string Ask(string shows)
            {
                var q = new HttpRequestMessage(HttpMethod.Post, WebTests.Address + "/api") { Content = new StringContent("{\"op\":\"status\"}", Encoding.UTF8, "application/json") };
                q.Headers.Add(OrbitWeb.DataModeHeader, shows);
                using (var r = http.Send(q)) return r.Content.ReadAsStringAsync().Result;
            }
            Check("a page showing the other data is told to refresh and nothing is done", Ask("demo").Contains("has just changed"));
            Check("and one showing the same data carries on", !Ask("live").Contains("has just changed"));
        });
    }

#pragma warning disable CA2100 // only names made above, never anything typed
    static void Do(NpgsqlDataSource db, string sql) { using (var c = db.CreateCommand(sql)) c.ExecuteNonQuery(); }
    static object One(NpgsqlDataSource db, string sql) { using (var c = db.CreateCommand(sql)) return c.ExecuteScalar(); }
#pragma warning restore CA2100

    // Review packs filed next to SAMSync's documents. KEEP IN STEP with shared.document_snapshots in db/013 (only the parts ORBIT fills in). Runs after Stored, which makes shared.accounts
    static void Papers(NpgsqlDataSource owner, string asOrbit, string login)
    {
        Section("Filing review packs in the shared documents");
        Do(owner, "DELETE FROM orbit.configurations WHERE config_key = 'orbit.workspace'");
        using (var db = PostgresWork.Open(asOrbit))
        {
            var work = new PostgresWork(db); work.Read();
            Func<string, int, Done> line = (customer, version) => new Done { Who = "samsync:nobody", Name = "Kim", Action = "PackSaved", What = "Saved a review pack", Customer = customer, Paper = new Paper { Id = new Guid("44444444-4444-4444-4444-444444444444"), Version = version, Title = "T", Html = "<p>hi</p>", Data = "{\"score\": 72}", Kind = "Review pack", Summary = "Pack v" + version, Points = "Technical health 72" } };
            var d = line("Northwind Ltd", 1); work.Write("{\"n\": 1}", new[] { d });
            Check("before there's anywhere to file it, everything else still saves", !d.Paper.Filed && work.Read()[0].Contains("1") && (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE action = 'PackSaved'") == 1);
            Do(owner, @"CREATE TABLE shared.document_snapshots (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), source_app text NOT NULL DEFAULT 'samsync' CHECK (source_app IN ('samsync', 'orbit', 'admin')), document_id uuid, account_id uuid REFERENCES shared.accounts(id) ON DELETE SET NULL, version_number int NOT NULL DEFAULT 1,
title text NOT NULL, status text NOT NULL DEFAULT 'Draft' CHECK (status IN ('Draft', 'Final')), is_frozen boolean NOT NULL DEFAULT false, data_snapshot_json jsonb NOT NULL DEFAULT '{}'::jsonb, rendered_html text NOT NULL, rendered_html_sha256 text NOT NULL, created_at timestamptz NOT NULL DEFAULT now(), created_by_user_id uuid REFERENCES shared.users(id), UNIQUE (source_app, document_id, version_number));
GRANT SELECT, INSERT, UPDATE ON shared.document_snapshots TO " + login);
            d = line("Northwind Ltd", 1); work.Write("{\"n\": 2}", new[] { d });
            Check("then it's filed against the right customer, finished and locked", d.Paper.Filed && (string)One(owner, "SELECT a.name || s.status || s.is_frozen || (s.data_snapshot_json->>'score') FROM shared.document_snapshots s JOIN shared.accounts a ON a.id = s.account_id WHERE s.source_app = 'orbit'") == "Northwind LtdFinaltrue72");
            var again = line("Northwind Ltd", 1); work.Write("{\"n\": 3}", new[] { again }); var two = line("Northwind Ltd", 2); work.Write("{\"n\": 4}", new[] { two });
            Check("a version is never written over, and the next one is added", !again.Paper.Filed && two.Paper.Filed && (long)One(owner, "SELECT count(*) FROM shared.document_snapshots") == 2);
            var gone = line("Gone Ltd", 5); work.Write("{\"n\": 5}", new[] { gone }); Check("an archived customer, or one SAMSync doesn't have, isn't filed", !gone.Paper.Filed && work.Read()[0].Contains("5"));

            // Issue #533: the entry in the customer's Sync activity log. db/039's table (the parts ORBIT touches), then db/117 itself, so its grants are the real ones
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "db", "117_orbit_activities.sql"))) folder = folder.Parent;
            Do(owner, @"DO $$ BEGIN CREATE ROLE role_orbit_api; EXCEPTION WHEN duplicate_object THEN NULL; END $$; GRANT role_orbit_api TO " + login + @";
CREATE SCHEMA IF NOT EXISTS samsync; GRANT USAGE ON SCHEMA samsync TO role_orbit_api;
CREATE TABLE samsync.account_activities (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE, activity_type text NOT NULL, activity_date date NOT NULL,
attendees text NOT NULL DEFAULT '', summary text NOT NULL, outcome text NOT NULL DEFAULT '', created_at timestamptz NOT NULL DEFAULT now(), created_by_user_id uuid REFERENCES shared.users(id), updated_at timestamptz NOT NULL DEFAULT now(),
updated_by_user_id uuid REFERENCES shared.users(id), archived_at timestamptz)");
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "117_orbit_activities.sql")));
            Func<string> entries = () => (string)One(owner, "SELECT string_agg(activity_type || '|' || summary || '|' || outcome || '|' || source_app || '|' || (archived_at IS NOT NULL), ',' ORDER BY summary) FROM samsync.account_activities");
            var noted = line("Northwind Ltd", 3); work.Write("{\"n\": 6}", new[] { noted });
            Check("a pack leaves one entry in the customer's Sync activities, marked as ORBIT's", entries() == "Review pack|Pack v3|Technical health 72|orbit|false"
                && (long)One(owner, "SELECT count(*) FROM samsync.account_activities a JOIN shared.accounts c ON c.id = a.account_id WHERE c.name = 'Northwind Ltd' AND a.activity_date = (now() AT TIME ZONE 'Europe/London')::date") == 1);
            work.Write("{\"n\": 7}", new[] { line("Northwind Ltd", 4) }); Check("a new version updates it instead of adding another", entries() == "Review pack|Pack v4|Technical health 72|orbit|false");
            Do(owner, "UPDATE samsync.account_activities SET archived_at = now()"); work.Write("{\"n\": 8}", new[] { line("Northwind Ltd", 5) });
            Check("one deleted in Sync stays deleted, and isn't added again", entries() == "Review pack|Pack v4|Technical health 72|orbit|true");
            var other = line("Northwind Ltd", 1); other.Paper.Id = Guid.NewGuid(); work.Write("{\"n\": 9}", new[] { other }); work.Write("{\"n\": 10}", new[] { line("Gone Ltd", 6) });
            Check("another document gets its own entry, and a customer Sync doesn't have gets none", (long)One(owner, "SELECT count(*) FROM samsync.account_activities") == 2 && work.Read()[0].Contains("10"));
            Do(owner, "REVOKE INSERT ON samsync.account_activities FROM role_orbit_api"); work.Write("{\"n\": 11}", new[] { line("Northwind Ltd", 7) });
            Check("when ORBIT can't write it, everything else still saves", work.Read()[0].Contains("11"));
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "117_orbit_activities.sql")));   // safe to run again, and puts the grants back
        }
    }

    // Issue #91: the Snow Atlas readings the connector platform stores. KEEP IN STEP with orbit.platform_checks and shared.accounts in db/002 (only the parts read)
    // Issue #21: the database function in db/051, now db/070's shared one, is the only way ORBIT can add to the "not sent" list. Runs after Stored, which makes shared.accounts
    static void Unsent(NpgsqlDataSource owner, string asOrbit, string login)
    {
        Section("Saving case requests that aren't sent to ServiceNow");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "db", "051_servicenow_codes_orbit_requests.sql"))) folder = folder.Parent;
        foreach (string role in new[] { "role_admin_api", "role_samsync_api", "role_orbit_api" }) Do(owner, "DO $$ BEGIN CREATE ROLE " + role + "; EXCEPTION WHEN duplicate_object THEN NULL; END $$");
        // Only the parts the function reads or writes. KEEP IN STEP with db/002 and db/012
        Do(owner, @"CREATE SCHEMA platform; ALTER TABLE shared.accounts ADD COLUMN servicenow_account_id text; ALTER TABLE shared.users ADD COLUMN servicenow_user_id text;
UPDATE shared.accounts SET servicenow_account_id = 'abc123' WHERE name = 'Northwind Ltd';
CREATE TABLE shared.platform_connections (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid, platform_type text NOT NULL, is_enabled boolean NOT NULL DEFAULT true, created_at timestamptz NOT NULL DEFAULT now(), archived_at timestamptz);
CREATE TABLE shared.connection_datasets (connection_id uuid NOT NULL, dataset_key text NOT NULL, filter_config_json jsonb NOT NULL);
CREATE TABLE platform.outbound_sync_jobs (id uuid PRIMARY KEY, connection_id uuid NOT NULL, source_app text NOT NULL, entity_table text NOT NULL, entity_id uuid NOT NULL, operation text NOT NULL, idempotency_key text NOT NULL UNIQUE, payload_json jsonb NOT NULL, status text NOT NULL DEFAULT 'Pending', external_id text, created_at timestamptz NOT NULL DEFAULT now());
CREATE TABLE shared.connector_records (connection_id uuid NOT NULL, dataset_key text NOT NULL, payload_json jsonb NOT NULL, archived_at timestamptz);
CREATE TABLE shared.contacts (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid, full_name text NOT NULL, servicenow_contact_id text, archived_at timestamptz);
CREATE TABLE shared.cases (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), case_number text, servicenow_case_id text, account_id uuid, is_active boolean NOT NULL DEFAULT true, archived_at timestamptz,
  opened_at timestamptz NOT NULL DEFAULT now(), resolved_at timestamptz, closed_at timestamptz, servicenow_updated_at timestamptz, updated_at timestamptz NOT NULL DEFAULT now())");
        Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "051_servicenow_codes_orbit_requests.sql")));
        Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "054_orbit_servicenow_default_group.sql")));
        // What db/002 and db/012 let ORBIT read
        Do(owner, "GRANT role_orbit_api TO " + login + "; GRANT SELECT ON shared.platform_connections, shared.cases, platform.outbound_sync_jobs TO role_orbit_api");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            Check("before db/069 has been run, automatic raising is off, not an error", AutoRaiseRules.Read(orbit).Count == 0);
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "069_servicenow_auto_raise.sql")));
            // From here on ORBIT's function hands over to the one it shares with SAMSync's health check advice (issue #434)
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "070_servicenow_case_requests_shared.sql")));
            var list = new NotSentList(orbit);
            var asked = new NewCase { Issue = "connector|CRM", Title = "It broke", Priority = "2 - High", Category = "Snow Atlas", Group = "SAM Technical", Team = "tech", FoundAt = "2026-12-01T07:00:00.0000000Z", First = "us" };
            string said = ""; try { list.Add("Northwind Ltd", asked); } catch (ServiceNowException e) { said = e.Message; }
            Check("with no ServiceNow connection in the admin console, it says to add one", said.StartsWith("Add a ServiceNow connection"));
            Do(owner, "INSERT INTO shared.platform_connections (platform_type) VALUES ('ServiceNow')");
            list.Add("Northwind Ltd", asked); asked.Title = "Still broken"; list.Add("Northwind Ltd", asked);
            Check("a request is kept once, as not sent, with the customer's account and the latest words",
                (string)One(owner, "SELECT string_agg(status || source_app || (payload_json->>'account') || (payload_json->>'priority') || (payload_json->>'short_description'), ',') FROM platform.outbound_sync_jobs") == "NotSentorbitabc1232Still broken");
            Do(owner, @"INSERT INTO shared.connection_datasets SELECT id, 'cases', '{""query"": ""active=true^assignment_group.nameINAsset Intelligence: SAM Technical,Other^ORassignment_group=third""}' FROM shared.platform_connections");
            string Group() => (string)One(owner, "SELECT payload_json->>'assignment_group' FROM platform.outbound_sync_jobs");
            list.Add("Northwind Ltd", asked); Check("a group that was picked is kept", Group() == "SAM Technical");
            asked.Group = ""; list.Add("Northwind Ltd", asked); Check("with none picked, the connector's first group is used", Group() == "Asset Intelligence: SAM Technical");
            bool refused = false; try { Do(orbit, "UPDATE platform.outbound_sync_jobs SET status = 'Pending'"); } catch (PostgresException) { refused = true; }
            Check("and ORBIT can't make it sendable", refused);
            // Once sent, the job's external_id is the new case's ServiceNow id, and the feed gives that case the problem it was raised for
            Do(owner, @"UPDATE platform.outbound_sync_jobs SET external_id = 'sys1';
INSERT INTO shared.cases (case_number, servicenow_case_id) VALUES ('CS1', 'sys1'), ('CS2', 'sys2')");
            Check("a sent request's case carries its ORBIT problem", (string)One(owner, "SELECT string_agg(c.case_number || '=' || x.issue, ',') FROM (" + SamSyncCustomers.CaseIssues + ") x(id, issue) JOIN shared.cases c ON c.id::text = x.id") == "CS1=connector|CRM");
            Do(owner, "UPDATE shared.cases SET is_active = false, opened_at = now() - interval '5 days', closed_at = now() - interval '2 days', account_id = (SELECT id FROM shared.accounts WHERE name = 'Northwind Ltd' LIMIT 1)");
            Check("and Team Day still knows it was ORBIT's once it has closed, which team raised it, how long it took, when ORBIT found it and who knew first", (string)One(owner, "SELECT string_agg(x.id || '=' || x.name || '=' || x.issue || '=' || x.team || '=' || (x.ended::date - x.opened::date) || '=' || x.found || '=' || x.first, ',') FROM (" + SamSyncCustomers.YearOrbit + ") x(id, name, issue, team, opened, ended, found, first)") == "sys1=Northwind Ltd=connector|CRM=tech=3=2026-12-01T07:00:00.0000000Z=us");
            // What ORBIT has asked for, so it never asks twice (RaiseNew in OrbitStore.cs)
            string Waiting() => One(orbit, "SELECT string_agg(a.name || '=' || x.issue || '=' || x.auto, ',' ORDER BY a.name) FROM (" + SamSyncCustomers.Asked + ") x(id, issue, at, auto) JOIN shared.accounts a ON a.id::text = x.id") as string;
            Check("once its case has closed, a problem isn't waiting for one", Waiting() == null);
            asked.Automatic = true; list.Add("Northwind Ltd", asked); Check("a new request is, and says ORBIT raised it by itself", Waiting() == "Northwind Ltd=connector|CRM=true" && (long)One(owner, "SELECT count(*) FROM platform.outbound_sync_jobs") == 2);
            asked.Automatic = false; list.Add("Northwind Ltd", asked); Check("until a person puts their own in its place", Waiting() == "Northwind Ltd=connector|CRM=false" && (long)One(owner, "SELECT count(*) FROM platform.outbound_sync_jobs") == 2);
            asked.Automatic = true; list.Add("Northwind Ltd", asked); list.Add("Fabrikam Ltd", asked); Check("a customer with no ServiceNow ID is found by name", Waiting() == "Fabrikam Ltd=connector|CRM=true,Northwind Ltd=connector|CRM=true");
            Do(owner, "UPDATE platform.outbound_sync_jobs SET external_id = 'sys2' WHERE external_id IS NULL AND payload_json->>'account' = 'abc123'; UPDATE shared.cases SET is_active = true, closed_at = NULL WHERE case_number = 'CS2'");
            Check("one that was sent still counts while its case is open, and the case says it was automatic", Waiting().EndsWith("Northwind Ltd=connector|CRM=true") && (string)One(orbit, "SELECT string_agg(c.case_number || '=' || x.issue || '=' || x.auto, ',') FROM (" + SamSyncCustomers.CaseIssues + ") x(id, issue, auto) JOIN shared.cases c ON c.id::text = x.id") == "CS2=connector|CRM=true");
            Do(owner, "UPDATE shared.cases SET is_active = false, closed_at = now() WHERE case_number = 'CS2'"); Check("and stops when it closes", Waiting() == "Fabrikam Ltd=connector|CRM=true");
            // What came in lately, for Team actions. KEEP IN STEP with db/002, 027 and 074 (only the parts read)
            Do(owner, @"ALTER TABLE shared.cases ADD short_description text, ADD raised_via text NOT NULL DEFAULT 'Unknown', ADD servicenow_assigned_to_name text, ADD assigned_user_id uuid, ADD is_vendor_case boolean NOT NULL DEFAULT false, ADD case_source text NOT NULL DEFAULT 'ServiceNow', ADD assignment_group text DEFAULT 'Asset Intelligence: SAM Technical';
DELETE FROM shared.cases;
INSERT INTO shared.cases (case_number, opened_at, is_active, closed_at, raised_via, servicenow_assigned_to_name, assignment_group, account_id) SELECT v.*, (SELECT id FROM shared.accounts WHERE name = 'Northwind Ltd' LIMIT 1) FROM (VALUES
 ('NEW', now(), true, NULL::timestamptz, 'ServiceNowCustomer', NULL, 'Asset Intelligence: SAM Technical'), ('OLD', now() - interval '60 days', true, NULL, 'ORBIT', 'Lee', 'Asset Intelligence: SAM Technical'),
 ('DONE', now() - interval '60 days', false, now(), 'ORBIT', 'Lee', 'Asset Intelligence: SAM Technical'), ('THEIRS', now(), true, NULL, 'ServiceNowCustomer', NULL, 'SAM Support')) v");
            Check("what came in lately, or was finished this month, and only SAM Technical's", (string)One(orbit, "SELECT string_agg(x.name || '=' || x.no || '=' || x.via || '=' || COALESCE(x.who, '') || '=' || (x.done <> ''), ',' ORDER BY x.no) FROM (" + SamSyncCustomers.Recent + ") x(name, no, title, opened, done, via, who, id)")
                == "Northwind Ltd=DONE=ORBIT=Lee=true,Northwind Ltd=NEW=ServiceNowCustomer==false");
            Settings(owner, orbit);
        }
    }

    // The admin console's Automatic raising settings (db/069), as ORBIT reads them
    static void Settings(NpgsqlDataSource owner, NpgsqlDataSource orbit)
    {
        Section("Reading the automatic raising settings");
        const string shared = "(SELECT id FROM shared.platform_connections WHERE platform_type = 'ServiceNow' AND account_id IS NULL)", northwind = "(SELECT id FROM shared.accounts WHERE name = 'Northwind Ltd')", own = "'77777777-7777-7777-7777-777777777777'";
        Func<string> covered = () => { var ids = AutoRaiseRules.Read(orbit).Select(r => "'" + r.Account + "'").ToList(); return ids.Count == 0 ? "" : (string)One(owner, "SELECT string_agg(name, ',' ORDER BY name) FROM shared.accounts WHERE id::text IN (" + string.Join(",", ids) + ")"); };
        Check("with nothing set, it's off", covered() == "");
        Do(owner, "INSERT INTO platform.servicenow_auto_raise (connection_id, switched_on_at) VALUES (" + shared + ", '2026-12-20T08:00:00Z')"); Check("and with settings saved but not switched on", covered() == "");
        Do(owner, "UPDATE platform.servicenow_auto_raise SET is_on = true, include_amber = true, kinds = '{connector,agents}', readings_before_raising = 3, max_per_customer_per_day = 4, max_per_day = 5");
        var r = AutoRaiseRules.Read(orbit).FirstOrDefault();
        Check("switched on, it covers every customer that isn't archived", covered().Contains("Fabrikam Ltd") && covered().Contains("Northwind Ltd") && !covered().Contains("Gone Ltd"));
        Check("with each setting as it was saved", r != null && r.Since == new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc) && r.Since.Kind == DateTimeKind.Utc && r.Amber && string.Join(",", r.Kinds) == "connector,agents" && r.Readings == 3 && r.PerCustomer == 4 && r.PerDay == 5 && r.Connection == (string)One(owner, "SELECT " + shared + "::text"));
        Do(owner, "UPDATE platform.servicenow_auto_raise SET all_customers = false, account_ids = ARRAY[" + northwind + "]"); Check("or only the customers that were chosen", covered() == "Northwind Ltd");
        // The database function puts a customer's request on their own connection, so its settings are the ones that count
        Do(owner, "INSERT INTO shared.platform_connections (id, account_id, platform_type) VALUES (" + own + ", " + northwind + ", 'ServiceNow')"); Check("a customer with a ServiceNow connection of their own goes by that one's settings, and it has none", covered() == "");
        Do(owner, "INSERT INTO platform.servicenow_auto_raise (connection_id, is_on, switched_on_at) VALUES (" + own + ", true, now())"); Check("until it's switched on there", covered() == "Northwind Ltd" && AutoRaiseRules.Read(orbit).Single().Connection == own.Trim('\''));
        Do(owner, "UPDATE shared.platform_connections SET is_enabled = false WHERE id = " + own); Check("a connection that's turned off raises nothing, and the shared one doesn't step in", covered() == "");
        Do(owner, "DELETE FROM shared.platform_connections WHERE id = " + own + "; UPDATE shared.platform_connections SET is_enabled = false WHERE platform_type = 'ServiceNow'"); Check("nor does the shared one when it's turned off", covered() == "");
        Do(owner, "UPDATE shared.platform_connections SET is_enabled = true WHERE platform_type = 'ServiceNow'"); Check("and it's back when that is", covered() == "Northwind Ltd");
        bool refused = false; try { Do(orbit, "UPDATE platform.servicenow_auto_raise SET max_per_day = 50"); } catch (PostgresException) { refused = true; } Check("ORBIT can read them but never change them", refused);
        string why = ""; Do(owner, "REVOKE SELECT ON platform.servicenow_auto_raise FROM role_orbit_api"); Check("when ORBIT isn't allowed to read them it's off, and it says why", AutoRaiseRules.Read(orbit, x => why = x).Count == 0 && why == "42501"); Do(owner, "GRANT SELECT ON platform.servicenow_auto_raise TO role_orbit_api");
        Do(owner, "DELETE FROM platform.servicenow_auto_raise");
    }

    // Owner decision H(c): Source health from the admin console's connections. Runs after Unsent, which makes the two tables. KEEP IN STEP with db/002 and db/012 (only the parts read)
    static void Sources(NpgsqlDataSource owner, string asOrbit, string login)
    {
        Section("Source health from the admin console's connections");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            Do(owner, @"ALTER TABLE shared.platform_connections ADD COLUMN consecutive_failures int NOT NULL DEFAULT 0, ADD COLUMN circuit_state text NOT NULL DEFAULT 'Closed';
ALTER TABLE shared.connection_datasets ADD COLUMN is_enabled boolean NOT NULL DEFAULT true, ADD COLUMN last_polled_at timestamptz, ADD COLUMN last_poll_status text;
REVOKE ALL ON shared.platform_connections, shared.connection_datasets FROM role_orbit_api;");
            Check("before ORBIT may read them, it says so instead of failing", Json.Read(SourceHealth.Read(orbit, DateTime.UtcNow)) is Dictionary<string, object> no && !Json.Bool(no, "read"));
            Do(owner, @"GRANT SELECT ON shared.platform_connections, shared.connection_datasets TO " + login + @";
UPDATE shared.connection_datasets SET last_polled_at = '2026-12-22T06:00:00Z', last_poll_status = 'Succeeded';
INSERT INTO shared.platform_connections (id, platform_type) VALUES ('55555555-5555-5555-5555-555555555555', 'SnowAtlas'), ('66666666-6666-6666-6666-666666666666', 'SnowAtlas');
INSERT INTO shared.platform_connections (platform_type, is_enabled) VALUES ('Aternity', false);
INSERT INTO shared.platform_connections (platform_type, archived_at) VALUES ('FlexeraOne', now());
INSERT INTO shared.connection_datasets (connection_id, dataset_key, filter_config_json, last_polled_at, last_poll_status) VALUES
 ('55555555-5555-5555-5555-555555555555', 'devices', '{}', '2026-12-23T07:00:00Z', 'Succeeded'), ('55555555-5555-5555-5555-555555555555', 'computers', '{}', '2026-12-23T08:00:00Z', 'Failed'),
 ('66666666-6666-6666-6666-666666666666', 'devices', '{}', '2026-12-23T05:00:00Z', 'Succeeded');");
            var types = Json.List(Json.Read(SourceHealth.Read(orbit, DateTime.UtcNow)) as Dictionary<string, object>, "sources");
            Func<string, Dictionary<string, object>> of = t => types.FirstOrDefault(x => Json.Str(x, "type") == t);
            var atlas = of("SnowAtlas"); var sn = of("ServiceNow"); var at = of("Aternity");
            Check("a failed data set marks its connection failing, and the last sync is the newest one that worked",
                atlas != null && Json.Int(atlas, "on") == 2 && Json.Int(atlas, "failing") == 1 && Json.Str(atlas, "last") == "2026-12-23T07:00:00Z");
            Check("a working one says so, a turned-off one isn't counted as on, and an archived one isn't there",
                sn != null && Json.Int(sn, "failing") == 0 && Json.Str(sn, "last") == "2026-12-22T06:00:00Z" && at != null && Json.Int(at, "on") == 0 && Json.Int(at, "off") == 1 && of("FlexeraOne") == null);
        }
    }

    // Issue #24: customers, account managers, contacts and aligned consultants go in SAMSync's tables too. db/056 copies what ORBIT already had, and every save after
    // that writes both. Runs after Unsent, which makes ORBIT's login a member of role_orbit_api. Only the parts used. KEEP IN STEP with db/002, 016 and 056
    static void Moved(NpgsqlDataSource owner, string asOrbit)
    {
        Section("Customers and their people in SAMSync's tables");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "db", "056_orbit_onto_shared_data.sql"))) folder = folder.Parent;
        string script = File.ReadAllText(Path.Combine(folder.FullName, "db", "056_orbit_onto_shared_data.sql"));
        Do(owner, @"CREATE SCHEMA IF NOT EXISTS samsync; GRANT USAGE ON SCHEMA samsync TO role_orbit_api;
ALTER TABLE shared.accounts ADD COLUMN account_manager text, ADD COLUMN created_by_user_id uuid REFERENCES shared.users(id), ADD COLUMN updated_at timestamptz NOT NULL DEFAULT now(), ADD COLUMN updated_by_user_id uuid REFERENCES shared.users(id);
CREATE TABLE samsync.lookup_catalog (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), category text NOT NULL, code text NOT NULL, display_name text NOT NULL, is_active boolean NOT NULL DEFAULT true, UNIQUE (category, code));
CREATE TABLE samsync.account_profiles (account_id uuid PRIMARY KEY REFERENCES shared.accounts(id) ON DELETE CASCADE, is_managed_service boolean NOT NULL DEFAULT false, intel_analyst_user_id uuid REFERENCES shared.users(id), intel_analyst_lookup_id uuid REFERENCES samsync.lookup_catalog(id),
 created_by_user_id uuid REFERENCES shared.users(id), updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid REFERENCES shared.users(id), archived_at timestamptz);
CREATE TABLE samsync.consultancy_projects (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid NOT NULL REFERENCES shared.accounts(id), consultant_user_id uuid REFERENCES shared.users(id), project_name text NOT NULL, status_code text NOT NULL DEFAULT 'New', work_type_code text, booked_at timestamptz,
 created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid REFERENCES shared.users(id), archived_at timestamptz);
INSERT INTO shared.accounts (name) VALUES ('Twin Ltd'), ('Twin Ltd');
INSERT INTO samsync.lookup_catalog (category, code, display_name) VALUES ('IntelligenceAnalyst', 'ian', 'Ian Analyst'), ('IntelligenceAnalyst', 'kim', 'Kim Test');
INSERT INTO samsync.consultancy_projects (account_id, project_name, created_at) VALUES ('11111111-1111-1111-1111-111111111111', 'Old', now() - interval '2 days'), ('11111111-1111-1111-1111-111111111111', 'New', now()),
 ('22222222-2222-2222-2222-222222222222', 'Done', now());
UPDATE samsync.consultancy_projects SET status_code = 'Completed' WHERE project_name = 'Done';
INSERT INTO samsync.lookup_catalog (category, code, display_name) VALUES ('ConsultancyStatus', 'InProgress', 'In Progress');
UPDATE samsync.consultancy_projects SET status_code = 'InProgress' WHERE project_name = 'Old';
UPDATE orbit.configurations SET value_json = jsonb_set(value_json, '{work}', '{""data"": {""cust"": {""Contoso New"": {""am"": ""Cy Ray"", ""sn"": {""sys"": ""abc999""}}}, ""am"": {""Northwind Ltd"": ""Alan AM"", ""Twin Ltd"": ""X""},
 ""svc"": {""Northwind Ltd"": {""intel"": true, ""intelName"": ""Ian Analyst"", ""cjt"": true, ""cjtName"": ""Kim Test""}}, ""align"": {""Northwind Ltd"": ""Kim Test"", ""Fabrikam Ltd"": ""Kim Test""}, ""raised"": {""Northwind Ltd"": [1]}}}') WHERE config_key = 'orbit.workspace'");
        const string All = "SELECT md5(string_agg(t, ',' ORDER BY t)) FROM (SELECT a::text AS t FROM shared.accounts a UNION ALL SELECT p::text FROM samsync.account_profiles p UNION ALL SELECT c::text FROM samsync.consultancy_projects c) x";
        Do(owner, script); string once = (string)One(owner, All);
        Check("a project shows SAMSync's status words, and an unknown code as it is", (string)One(owner, "SELECT string_agg(x.s, ',' ORDER BY x.s) FROM (" + SamSyncCustomers.Projects + ") x(a, n, s, w, u)") == "Completed,In Progress,New");
        Check("the copy fills an empty account manager, marked as set by hand", (string)One(owner, "SELECT account_manager || (account_manager_set_locally_at IS NOT NULL) FROM shared.accounts WHERE name = 'Northwind Ltd'") == "Alan AMtrue");
        Check("the Intelligence contact from SAMSync's list, the CJT contact, and the consultant of the newest open project",
            (string)One(owner, "SELECT l.display_name || u.full_name FROM samsync.account_profiles p JOIN samsync.lookup_catalog l ON l.id = p.intel_analyst_lookup_id JOIN shared.users u ON u.id = p.cjt_contact_user_id WHERE p.account_id = '11111111-1111-1111-1111-111111111111'") == "Ian AnalystKim Test"
            && (string)One(owner, "SELECT string_agg(c.project_name || ':' || COALESCE(u.full_name, '-'), ',' ORDER BY c.project_name) FROM samsync.consultancy_projects c LEFT JOIN shared.users u ON u.id = c.consultant_user_id") == "Done:-,New:Kim Test,Old:-");
        Check("a customer added in ORBIT is added, with its ServiceNow account and manager", (string)One(owner, "SELECT servicenow_account_id || account_manager FROM shared.accounts WHERE name = 'Contoso New'") == "abc999Cy Ray");
        Check("a name two customers share is left alone, and no case is copied", (long)One(owner, "SELECT count(*) FROM shared.accounts WHERE name = 'Twin Ltd' AND account_manager IS NOT NULL") == 0);
        Do(owner, script); Check("running it again changes nothing", (string)One(owner, All) == once);

        using (var db = PostgresWork.Open(asOrbit))
        {
            var work = new PostgresWork(db); work.Read();
            int n = 0; Func<string, SharedChange, string> save = (customer, change) =>
            {
                try { work.Write("{\"n\": " + (++n) + "}", new[] { new Done { Who = "samsync:" + One(owner, "SELECT id FROM shared.users WHERE full_name = 'Kim Test'"), Name = "Kim", Action = "Saved", What = "Saved", Customer = customer, Shared = change } }); return ""; }
                catch (NotShared e) { work.Read(); return e.Message; }
            };
            Check("an account manager saved in ORBIT lands in SAMSync, by whom and marked as set by hand", save("Fabrikam Ltd", new SharedChange { Am = "Fay Lee" }) == ""
                && (string)One(owner, "SELECT a.account_manager || (a.account_manager_set_locally_at IS NOT NULL) || u.full_name FROM shared.accounts a JOIN shared.users u ON u.id = a.updated_by_user_id WHERE a.name = 'Fabrikam Ltd'") == "Fay Leetrue" + "Kim Test");
            string before = work.Read()[0];
            Check("a name two customers share is refused, saying so, and nothing is saved", save("Twin Ltd", new SharedChange { Am = "X" }).Contains("more than one customer called Twin Ltd") && work.Read()[0] == before);
            Check("as is a customer SAMSync doesn't have, or a person it doesn't know", save("Nobody Ltd", new SharedChange { Am = "X" }).Contains("no customer called Nobody Ltd")
                && save("Fabrikam Ltd", new SharedChange { Am = "Not Saved", Cjt = "Nobody Here" }).Contains("nobody called Nobody Here") && (string)One(owner, "SELECT account_manager FROM shared.accounts WHERE name = 'Fabrikam Ltd'") == "Fay Lee");
            Do(owner, "UPDATE shared.users SET team_name = NULL WHERE full_name = 'Kim Test'");   // SAM Technical, so no analyst or CJT contact until then
            Check("contacts land on the customer's profile as Sync users, made if they had none", save("Fabrikam Ltd", new SharedChange { Intel = "Kim Test", Cjt = "Kim Test" }) == ""
                && (string)One(owner, "SELECT i.full_name || u.full_name || (p.intel_analyst_lookup_id IS NULL) FROM samsync.account_profiles p JOIN shared.users i ON i.id = p.intel_analyst_user_id JOIN shared.users u ON u.id = p.cjt_contact_user_id WHERE p.account_id = '22222222-2222-2222-2222-222222222222'") == "Kim TestKim Testtrue");
            Do(owner, "UPDATE shared.users SET team_name = 'Delivery' WHERE full_name = 'Kim Test'");
            Check("somebody whose team doesn't do that work can't be newly made analyst, CJT contact or consultant, as in Sync",
                save("Northwind Ltd", new SharedChange { Intel = "Kim Test" }).Contains("team (Delivery) doesn't do that work") && save("Brand Other Ltd", new SharedChange { Add = true, Cjt = "Kim Test" }).Contains("doesn't do that work")
                && save("Fabrikam Ltd", new SharedChange { Align = "Kim Test" }).Contains("doesn't do that work") && (long)One(owner, "SELECT count(*) FROM shared.accounts WHERE name = 'Brand Other Ltd'") == 0);
            Check("but who a customer already has can be saved again", save("Fabrikam Ltd", new SharedChange { Intel = "Kim Test", Cjt = "Kim Test" }) == "");
            Do(owner, "ALTER TABLE shared.users ADD COLUMN can_be_assigned boolean NOT NULL DEFAULT true; UPDATE shared.users SET team_name = NULL, can_be_assigned = false WHERE full_name = 'Kim Test'");
            Check("somebody Sync doesn't let work be given to can't be made CJT contact, but one already there can be saved again",
                save("Northwind Ltd", new SharedChange { Cjt = "Kim Test" }) == "" && save("Brand Other Ltd", new SharedChange { Add = true, Cjt = "Kim Test" }).Contains("doesn't let work be given to Kim Test"));
            Do(owner, "ALTER TABLE shared.users DROP COLUMN can_be_assigned; UPDATE shared.users SET team_name = 'SAM Technical' WHERE full_name = 'Kim Test'");
            Check("a consultant with no open project in SAMSync stays ORBIT's alone", save("Fabrikam Ltd", new SharedChange { Align = "Kim Test" }) == "" && One(owner, "SELECT consultant_user_id FROM samsync.consultancy_projects WHERE project_name = 'Done'") is DBNull);
            Check("a customer added in ORBIT is added to SAMSync once", save("Brand New Ltd", new SharedChange { Add = true, Am = "Bo" }) == "" && save("Brand New Ltd", new SharedChange { Add = true }) == ""
                && (long)One(owner, "SELECT count(*) FROM shared.accounts WHERE name = 'Brand New Ltd' AND account_manager = 'Bo'") == 1);
            bool refused = false; try { Do(db, "UPDATE shared.accounts SET name = 'Renamed' WHERE name = 'Fabrikam Ltd'"); } catch (PostgresException) { refused = true; }
            Check("and ORBIT can change nothing else about a customer", refused);

            // db/058 takes ORBIT's own copy out, but only once every entry in it matches the shared tables
            string drop = File.ReadAllText(Path.Combine(folder.FullName, "db", "058_drop_orbit_own_customer_tables.sql"));
            const string Kept = "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.workspace'";
            Do(owner, @"UPDATE orbit.configurations SET value_json = jsonb_build_object('save', 50, 'work', '{""data"": {""cust"": {""Contoso New"": {""am"": ""Cy Ray""}}, ""am"": {""Northwind Ltd"": ""Alan AM"", ""Twin Ltd"": ""X""},
 ""svc"": {""Northwind Ltd"": {""intel"": true, ""intelName"": ""Ian Analyst"", ""cjt"": true, ""cjtName"": ""Kim Test""}, ""Fabrikam Ltd"": {""intel"": false, ""cjt"": false}}, ""align"": {""Northwind Ltd"": ""Kim Test""}, ""rules"": {""Northwind Ltd"": {""t"": 1}}}}'::jsonb) WHERE config_key = 'orbit.workspace'");
            string held = (string)One(owner, Kept);
            Do(owner, drop); Check("with one entry SAMSync can't match, nothing is taken out", (string)One(owner, Kept) == held);
            Do(owner, "UPDATE shared.accounts SET archived_at = now() WHERE id = (SELECT min(id::text)::uuid FROM shared.accounts WHERE name = 'Twin Ltd'); UPDATE shared.accounts SET account_manager = 'X' WHERE name = 'Twin Ltd' AND archived_at IS NULL");
            work.Read(); Do(owner, drop); string after = (string)One(owner, Kept);
            Check("once everything matches, ORBIT's customers, people and cases go, and the rest of its work stays", !after.Contains("Contoso New") && !after.Contains("\"am\"") && !after.Contains("Kim Test") && after.Contains("\"rules\"")
                && (long)One(owner, "SELECT (value_json->>'save')::bigint FROM orbit.configurations WHERE config_key = 'orbit.workspace'") == 51);
            Do(owner, drop); Check("running it again changes nothing", (string)One(owner, Kept) == after);
            bool stale = false; try { work.Write("{}"); } catch (SavedElsewhere) { stale = true; }
            Check("an ORBIT still holding the old copy can't save it back", stale);
        }
    }

    // Customer Journey (db/118): what ORBIT saves is what Sync shows, and what the pages read back. Runs last, when ORBIT's login is a member of role_orbit_api.
    // Only the parts used. KEEP IN STEP with db/002, 010, 039 and 098. account_activities and its review packs are Papers' (db/117)
    // Issue #565: the stored-readings pass records each run for the admin console, takes its Run now once, and never runs twice at once
    static void Jobs(NpgsqlDataSource owner, string asOrbit)
    {
        Section("The admin console's Scheduled jobs page");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "db", "126_scheduled_job_state.sql"))) folder = folder.Parent;
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            var job = new ScheduledJob(orbit, ScheduledJob.StoredReadingsKey);
            Check("before db/126 the pass still runs, just unrecorded, and there's no Run now to take", job.Run(() => true) && !job.Asked());
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "126_scheduled_job_state.sql")));   // after Unsent, so role_orbit_api exists and ORBIT's login is in it
            Func<string> state = () => (string)One(owner, "SELECT last_status || '|' || coalesce(last_message, '') || '|' || (last_finished_at IS NOT NULL) FROM platform.scheduled_job_state WHERE job_key = 'orbit.stored-readings'");
            bool inner = true;
            Check("a pass is recorded as it runs and when it finishes", job.Run(() => { inner = job.Run(() => true); return state() == "running||false"; }) && state() == "succeeded||true");
            Check("a second pass while one is going is skipped, not run alongside it", !inner);
            job.Run(() => false);
            Check("a pass that fails says so, in words that name nobody", state() == "failed|ORBIT couldn't finish taking in the stored readings. ORBIT's log has the reason.|true");
            Check("with no Run now waiting there's nothing to take", !job.Asked());
            Do(owner, "UPDATE platform.scheduled_job_state SET run_requested_at = now() WHERE job_key = 'orbit.stored-readings'");
            Check("the admin console's Run now is taken once, so two copies of ORBIT don't both run it", job.Asked() && !job.Asked());
        }
    }

    static void Journeys(NpgsqlDataSource owner, string asOrbit)
    {
        Section("Customer Journey's work in the tables shared with Sync");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "db", "118_customer_journey.sql"))) folder = folder.Parent;
        string script = File.ReadAllText(Path.Combine(folder.FullName, "db", "118_customer_journey.sql"));
        Do(owner, @"CREATE TABLE shared.account_renewals (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid NOT NULL REFERENCES shared.accounts(id), start_date date NOT NULL, end_date date NOT NULL, is_expired boolean NOT NULL DEFAULT false, is_notice_served boolean NOT NULL DEFAULT false,
 updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid REFERENCES shared.users(id), archived_at timestamptz);
CREATE TABLE shared.timeline_notes (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), entity_type text NOT NULL, entity_id uuid NOT NULL, author_user_id uuid REFERENCES shared.users(id), body text NOT NULL, created_at timestamptz NOT NULL DEFAULT now(), archived_at timestamptz);
CREATE TABLE samsync.calendar_schedule_rules (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), event_type text NOT NULL);
CREATE TABLE samsync.calendar_events (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), rule_id uuid REFERENCES samsync.calendar_schedule_rules(id), account_id uuid NOT NULL REFERENCES shared.accounts(id), title text NOT NULL, event_type text NOT NULL, scheduled_date date NOT NULL,
 status text NOT NULL DEFAULT 'Planned' CHECK (status IN ('Planned', 'Confirmed', 'Completed', 'Cancelled')), is_date_overridden boolean NOT NULL DEFAULT false, notes text NOT NULL DEFAULT '', created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
 created_by_user_id uuid REFERENCES shared.users(id), updated_by_user_id uuid REFERENCES shared.users(id));
ALTER TABLE samsync.account_activities ADD COLUMN follow_up_date date, ADD COLUMN follow_up_owner text, ADD COLUMN follow_up_owner_user_id uuid REFERENCES shared.users(id), ADD COLUMN follow_up_done boolean NOT NULL DEFAULT false;
GRANT SELECT ON shared.contacts TO role_orbit_api;
INSERT INTO shared.contacts (account_id, full_name) VALUES ('22222222-2222-2222-2222-222222222222', 'Sam Buyer'), ('22222222-2222-2222-2222-222222222222', 'Not There'), ('11111111-1111-1111-1111-111111111111', 'Sam Buyer');
CREATE TABLE samsync.consultancy_tasks (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), project_id uuid REFERENCES samsync.consultancy_projects(id), assigned_user_id uuid REFERENCES shared.users(id), task_name text NOT NULL, status_code text NOT NULL DEFAULT 'New', booked_at timestamptz, created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(), archived_at timestamptz);
ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS raised_via text NOT NULL DEFAULT 'Unknown', ADD COLUMN IF NOT EXISTS case_source text NOT NULL DEFAULT 'ServiceNow', ADD COLUMN IF NOT EXISTS is_vendor_case boolean NOT NULL DEFAULT false;
INSERT INTO samsync.consultancy_projects (id, account_id, project_name, status_code, updated_at) VALUES ('77777777-7777-7777-7777-777777777777', '22222222-2222-2222-2222-222222222222', 'Setting up', 'InProgress', now()), ('88888888-8888-8888-8888-888888888888', '22222222-2222-2222-2222-222222222222', 'Long ago', 'Completed', '2026-05-05T12:00:00Z');");
        foreach (string before in new[] { "109_activity_contacts.sql", "111_timeline_dates.sql" }) Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", before)));
        const string fab = "22222222-2222-2222-2222-222222222222";
        string kim = "samsync:" + One(owner, "SELECT id FROM shared.users WHERE full_name = 'Kim Test'");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            var work = new JourneyWork(orbit);
            Func<string, object[], string> save = (what, q) => { try { work.Do(what, Journey.Check(what, With(q), "cjt", true), kim); return ""; } catch (JourneyRefused e) { return e.Code; } };
            Func<string, List<string>> read = sql => { var l = new List<string>(); using (var c = orbit.CreateCommand(sql)) using (var r = c.ExecuteReader()) while (r.Read()) l.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "" : r.GetValue(i) is DateOnly d ? d.ToString("yyyy-MM-dd") : r.GetValue(i).ToString()))); return l; };
            Func<string, string, bool> cannot = (sql, code) => { try { Do(orbit, sql); return false; } catch (PostgresException e) { return e.SqlState == code; } };
            var book = new object[] { "account", fab, "kind", "QBR", "title", "Journey review", "day", (DateTime.UtcNow.Month < 7 ? DateTime.UtcNow.Year : DateTime.UtcNow.Year + 1) + "-07-14", "time", "10:00", "mins", 60, "people", "sarah@fabrikam.example" };
            Check("before the script has run, nothing is saved and the page is told why, and projects still show", save("book", book) == "notyet" && read(SamSyncCustomers.Projects).Any(p => p.Contains("Setting up")));
            Do(owner, script); Do(owner, script);
            Check("running it twice is safe, and a project finished before anybody recorded the day isn't given a made-up one", read(SamSyncCustomers.Projects).Any(p => p.Contains("Long ago") && p.EndsWith("||")));

            Do(owner, @"UPDATE samsync.consultancy_projects SET due_on = '2027-01-20', waiting_on = 'Their firewall change' WHERE project_name = 'Setting up';
INSERT INTO samsync.consultancy_tasks (project_id, task_name, status_code, booked_at) VALUES ('77777777-7777-7777-7777-777777777777', 'Connector', 'InProgress', '2026-12-10T09:00:00Z'), ('77777777-7777-7777-7777-777777777777', 'Kick-off', 'Completed', '2026-12-01T09:00:00Z'), ('88888888-8888-8888-8888-888888888888', 'Old step', 'Completed', NULL);
INSERT INTO shared.timeline_notes (entity_type, entity_id, body, created_at) VALUES ('Project', '77777777-7777-7777-7777-777777777777', 'First note', now() - interval '2 days'), ('Project', '77777777-7777-7777-7777-777777777777', 'Latest note', now()), ('Account', '" + fab + "', 'About the customer', now())");
            Check("ORBIT reads what the consultant is doing: when it finishes, what it's waiting on, the steps in order and the last note", read(SamSyncCustomers.Projects).Any(p => p.Contains("|2027-01-20|Their firewall change|"))
                && string.Join(",", read(SamSyncCustomers.Steps).Select(x => x.Split('|')[1])) == "Kick-off,Connector" && read(SamSyncCustomers.Notes).Single().Contains("Latest note"));
            Check("but no other notes, which stay Sync's", cannot("SELECT body FROM shared.timeline_notes", "42501") && read("SELECT body FROM samsync.project_notes").Count == 2);
            // What they agreed to (db/141, the real script): ORBIT only reads it, and never sees a line that was taken back
            Do(owner, "ALTER TABLE samsync.consultancy_projects ADD COLUMN IF NOT EXISTS sow_name text; UPDATE samsync.consultancy_projects SET sow_name = 'SOW-1' WHERE project_name = 'Setting up'");
            bool noSow = cannot(SamSyncCustomers.Sow, "42P01"); string sowScript = File.ReadAllText(Path.Combine(folder.FullName, "db", "141_sow_lines.sql")); Do(owner, sowScript); Do(owner, sowScript);
            Do(owner, @"INSERT INTO samsync.sow_lines (id, project_id, kind, item_type, item, quantity, reason, happened_on, agreed_by_contact_id, takes_back_id, recorded_by_user_id) SELECT l.id::uuid, '77777777-7777-7777-7777-777777777777', l.kind, l.type, l.item, l.n, l.why, l.day::date, (SELECT id FROM shared.contacts WHERE full_name = 'Not There'), l.back::uuid, (SELECT id FROM shared.users WHERE full_name = 'Kim Test')
 FROM (VALUES ('55555555-5555-4555-8555-555555555551', 'Signed', '', '', NULL::int, '', '2026-01-12', NULL), ('55555555-5555-4555-8555-555555555552', 'Agreed', 'Devices', '', 1200, '', '2026-01-12', NULL), ('55555555-5555-4555-8555-555555555553', 'Agreed', 'Connector', 'Wrong one', NULL, '', '2026-01-12', NULL), ('55555555-5555-4555-8555-555555555554', 'Taken back', '', '', NULL, 'Typed by mistake', '2026-01-13', '55555555-5555-4555-8555-555555555553')) l(id, kind, type, item, n, why, day, back)");
            var sowRows = read(SamSyncCustomers.Sow);
            Check("ORBIT reads what they agreed to and who agreed it, without what was taken back, once Sync has it", noSow && sowRows.Count == 2 && sowRows.All(x => x.StartsWith(fab + "|77777777-7777-7777-7777-777777777777|Setting up|SOW-1|") && x.EndsWith("|2026-01-12|Not There")) && sowRows.Any(x => x.Contains("|Agreed|Devices||1200|")));
            Check("and can't add to it", cannot("INSERT INTO samsync.sow_lines (project_id, kind, happened_on, recorded_by_user_id) SELECT project_id, 'Signed off', happened_on, recorded_by_user_id FROM samsync.sow_lines LIMIT 1", "42501"));
            // db/168: a new version of the SOW. ORBIT reads only that one
            string versions = File.ReadAllText(Path.Combine(folder.FullName, "db", "168_sow_led_projects.sql")); Do(owner, versions); Do(owner, versions);
            Do(owner, "INSERT INTO samsync.sow_lines (project_id, version, kind, item_type, item, happened_on, recorded_by_user_id) SELECT project_id, 2, 'Agreed', 'Platform', 'Snow Atlas', happened_on, recorded_by_user_id FROM samsync.sow_lines LIMIT 1");
            var latest = read(SamSyncCustomers.Sow);
            Check("after a new SOW version ORBIT reads only that one", latest.Count == 1 && latest[0].Contains("|Agreed|Platform|Snow Atlas|"));
            // db/169: the CJT who manages a project
            string managed = File.ReadAllText(Path.Combine(folder.FullName, "db", "169_project_cjt.sql")); Do(owner, managed); Do(owner, managed);
            Do(owner, "UPDATE samsync.consultancy_projects SET cjt_user_id = (SELECT id FROM shared.users WHERE full_name = 'Kim Test') WHERE project_name = 'Setting up'");
            Check("ORBIT reads who in Customer Journey manages a project, and nobody for one without", read(SamSyncCustomers.Projects).Any(p => p.Contains("Setting up") && p.Split('|')[10] == "Kim Test") && read(SamSyncCustomers.Projects).Any(p => p.Contains("Long ago") && p.Split('|')[10] == ""));
            // db/170: the time taken. The queries also read it before the script has run
            Check("before db/170, the steps still read, with no time taken", read(SamSyncCustomers.Steps).All(x => x.EndsWith("|")));
            string timing = File.ReadAllText(Path.Combine(folder.FullName, "db", "170_project_time.sql")); Do(owner, timing); Do(owner, timing);
            Do(owner, "UPDATE samsync.consultancy_tasks SET actual_hours = 2.5 WHERE task_name = 'Kick-off'");
            Check("ORBIT reads the time taken on a step, and who is still here on a project", read(SamSyncCustomers.Steps).Any(x => x.EndsWith("|2.50")) && read(SamSyncCustomers.Projects).Any(p => p.Contains("Setting up") && p.Contains("|Kim Test|") && p.Contains("|False|")));
            // Case drivers (issue #682): its queries run on the real tables, with db/096's problems
            Do(owner, "ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS category text, ADD COLUMN IF NOT EXISTS short_description text, ADD COLUMN IF NOT EXISTS opened_at timestamptz NOT NULL DEFAULT now(); CREATE TABLE IF NOT EXISTS shared.app_settings (key text PRIMARY KEY, value text NOT NULL)");
            foreach (string problems in new[] { "096_problems.sql", "154_orbit_reads_problem_products.sql" }) Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", problems)));
            Do(owner, "INSERT INTO shared.cases (case_number, account_id, category) VALUES ('DRV1', '" + fab + "', 'Licensing'); INSERT INTO samsync.problems (title, product) VALUES ('p', 'Snow Atlas'); INSERT INTO samsync.problem_cases (problem_id, case_id) SELECT p.id, c.id FROM samsync.problems p, shared.cases c WHERE p.title = 'p' AND c.case_number = 'DRV1'");
            Check("ORBIT reads the cases, products and spike settings behind Case drivers", (long)One(owner, "SELECT count(*) FROM (" + SamSyncCustomers.DriverCases + ") x WHERE x.case_number = 'DRV1' AND x.category = 'Licensing'") == 1
                && read(SamSyncCustomers.CaseProducts).Single().EndsWith("|Snow Atlas") && One(owner, "SELECT count(*) FROM (" + SamSyncCustomers.SpikeSettings + ") x") is long);
            Do(owner, "UPDATE samsync.consultancy_projects SET status_code = 'Completed' WHERE project_name = 'Setting up'");
            Check("finishing one dates it today, whichever app did it", (bool)One(owner, "SELECT completed_at > now() - interval '1 hour' FROM samsync.consultancy_projects WHERE project_name = 'Setting up'"));

            Check("a call booked in ORBIT is a confirmed one in Sync, at that UK time, run by whoever booked it", save("book", book) == ""
                && (string)One(owner, "SELECT status || to_char(starts_at AT TIME ZONE 'UTC', ' HH24:MI ') || duration_minutes || ' ' || u.full_name FROM samsync.calendar_events e JOIN shared.users u ON u.id = e.organiser_user_id") == "Confirmed 09:00 60 Kim Test");
            Do(owner, "INSERT INTO samsync.calendar_events (account_id, title, event_type, scheduled_date) VALUES ('" + fab + "', 'Planned by a rule', 'QBR', (now() AT TIME ZONE 'Europe/London')::date + 30)");
            var plan = read(SamSyncCustomers.Meetings).Select(m => m.Split('|')).First(m => m[2] == "Planned by a rule"); string soon = DateTime.UtcNow.AddDays(35).ToString("yyyy-MM-dd");
            var move = new object[] { "account", fab, "id", plan[1], "at", plan[12], "kind", "QBR", "title", "Journey review", "day", soon, "time", "14:30", "mins", 60 };
            Check("booking one the rules planned makes it the same meeting, not a second", save("book", move) == "" && (long)One(owner, "SELECT count(*) FROM samsync.calendar_events") == 2 && (string)One(owner, "SELECT status || is_date_overridden || scheduled_date FROM samsync.calendar_events WHERE id = '" + plan[1] + "'") == "Confirmedtrue" + soon);
            Check("and a page still holding the old one is told somebody got there first", save("book", move) == "again" && save("cancel", new object[] { "account", fab, "id", plan[1], "at", plan[12] }) == "again");
            Check("another customer's meeting can't be changed by naming it", save("cancel", new object[] { "account", "11111111-1111-1111-1111-111111111111", "id", plan[1], "at", read(SamSyncCustomers.Meetings).Select(m => m.Split('|')).First(m => m[1] == plan[1])[12] }) == "again");
            Check("writing it up finishes the meeting, and the next step belongs to a person Sync knows", save("wrote", new object[] { "account", fab, "id", plan[1], "kind", "QBR", "day", DateTime.UtcNow.ToString("yyyy-MM-dd"), "people", "sam buyer; Somebody New", "summary", "Spoke about the move", "next", soon, "nextWho", "Kim Test" }) == ""
                && (string)One(owner, "SELECT e.status || u.full_name FROM samsync.calendar_events e, samsync.account_activities a JOIN shared.users u ON u.id = a.follow_up_owner_user_id WHERE e.id = '" + plan[1] + "'") == "CompletedKim Test");
            Check("the contact who was on it is linked, so Sync's last spoke to is right, and nobody else is", (string)One(owner, "SELECT string_agg(c.full_name || (c.account_id = '" + fab + "') || a.source_app, ',') FROM samsync.activity_contacts l JOIN shared.contacts c ON c.id = l.contact_id JOIN samsync.account_activities a ON a.id = l.activity_id") == "Sam Buyertrueorbit");
            Check("a review pack ORBIT made isn't a time we spoke to them", (long)One(owner, "SELECT count(*) FROM samsync.account_activities WHERE source_ref IS NOT NULL AND archived_at IS NULL") > 0 && read(SamSyncCustomers.Spoken).Count == 1);
            var spoke = read(SamSyncCustomers.Spoken).Single().Split('|'); Check("it reads back, and the next step can be ticked off", spoke[8] == "Kim Test" && spoke[9] == "False" && save("follow", new object[] { "account", fab, "id", spoke[1] }) == "" && read(SamSyncCustomers.Spoken).Single().Split('|')[9] == "True");
            var here = read(SamSyncCustomers.Meetings).Select(m => m.Split('|')).First(m => m[4] == "Confirmed");
            Check("a cancelled one goes from the pages", save("cancel", new object[] { "account", fab, "id", here[1], "at", here[12] }) == "" && !read(SamSyncCustomers.Meetings).Any(m => m.Contains(here[1])));

            // Renewal risk signals (issue #682): the reads run on the real tables, and a factor marked as known is saved and logged
            Do(owner, "ALTER TABLE shared.contacts ADD COLUMN IF NOT EXISTS stakeholder_role text, ADD COLUMN IF NOT EXISTS application_last_active_at timestamptz; UPDATE shared.contacts SET stakeholder_role = 'Champion', application_last_active_at = '2026-01-05T10:00:00Z' WHERE full_name = 'Not There'");
            var mark = new object[] { "account", fab, "factor", "noActivity", "facts", "never", "reason", "On their summer break" };
            Check("before db/155 nothing is marked, and the page is told why", save("known", mark) == "notyet");
            string risk = File.ReadAllText(Path.Combine(folder.FullName, "db", "155_renewal_risk_factors.sql")); Do(owner, risk); Do(owner, risk);
            Check("ORBIT reads when anything was last logged and when a champion was last active, never who", read(SamSyncCustomers.LastTouch).Any(x => x.StartsWith(fab + "|")) && read(SamSyncCustomers.ChampionSeen).Single() == fab + "|2026-01-05");
            Check("a factor marked as known is kept with why, and marking it again replaces it", save("known", mark) == "" && save("known", mark) == "" && read(SamSyncCustomers.KnownFactors).Single() == fab + "|noActivity|never");
            Check("and it's in the audit log with the reason", (string)One(owner, "SELECT diff_json ->> 'reason' FROM shared.audit_log WHERE action = 'RenewalRiskFactorKnown' LIMIT 1") == "On their summer break");

            var promises = new[] { With("what", "A review every three months", "team", "cjt", "every", 3, "counts", "QBR"), With("what", "A kick-off", "team", "cjt", "every", 0, "counts", "") };
            Check("an admin types in a service with what it promises", save("services", new object[] { "name", "Everyday service", "plat", "", "silent", "Stops", "amount", 12, "unit", "working days", "reviews", 3, "calls", 30, "promises", promises }) == "" && read(SamSyncCustomers.Services).Count == 1 && read(SamSyncCustomers.Promises).Count == 2);
            string svc = read(SamSyncCustomers.Services)[0].Split('|')[0], promise = read(SamSyncCustomers.Promises)[0].Split('|')[1];
            Check("two can't have the same name", save("services", new object[] { "name", "everyday SERVICE", "silent", "Ask", "unit", "days", "reviews", 0, "calls", 0 }) == "bad" && read(SamSyncCustomers.Services).Count == 1);
            Check("taking a line out puts it away, and the one kept keeps its place", save("services", new object[] { "id", svc, "name", "Everyday service", "silent", "Stops", "amount", 12, "unit", "working days", "reviews", 3, "calls", 30, "promises", new[] { With("id", promise, "what", "A review every three months", "team", "cjt", "every", 3, "counts", "QBR") } }) == ""
                && read(SamSyncCustomers.Promises).Single().Split('|')[1] == promise && (long)One(owner, "SELECT count(*) FROM samsync.service_promises") == 2);
            Do(owner, "INSERT INTO shared.account_renewals (account_id, start_date, end_date) VALUES ('" + fab + "', '2026-04-01', '2099-03-31')");
            var deal = read(SamSyncCustomers.Deals).Single().Split('|'); var told = new object[] { "account", fab, "id", deal[1], "at", deal[9], "service", svc, "told", "2026-12-01", "answer", "Staying" };
            Check("which service they're on, when they were told and what they said are on the renewal Sync shows, and by whom", save("renewal", told) == "" && read(SamSyncCustomers.Deals).Single().Contains("|" + svc + "|2026-12-01|Kim Test|Staying|") && save("renewal", told) == "again");
            Check("ORBIT can't change anything else about a renewal, or delete a call", cannot("UPDATE shared.account_renewals SET end_date = '2030-01-01'", "42501") && cannot("DELETE FROM samsync.calendar_events", "42501") && cannot("DELETE FROM samsync.account_activities", "42501"));
            var keep = new object[] { "account", fab, "promise", promise, "day", "2026-12-20" }; Check("a promise is ticked once a day however often it's pressed, and can be unticked", save("kept", keep) == "" && save("kept", keep) == "" && read(SamSyncCustomers.KeptOnes).Single().EndsWith("|2026-12-20")
                && save("kept", keep.Concat(new object[] { "done", false }).ToArray()) == "" && read(SamSyncCustomers.KeptOnes).Count == 0);

            Do(owner, @"INSERT INTO shared.cases (account_id, is_active, opened_at, resolved_at, raised_via) VALUES ('" + fab + "', false, '2026-11-20T10:00:00Z', '2026-12-04T10:00:00Z', 'ServiceNowCustomer'), ('" + fab + "', false, '2026-12-05T10:00:00Z', '2026-12-07T10:00:00Z', 'ORBIT'), ('" + fab + "', true, '2026-12-10T10:00:00Z', NULL, 'ServiceNowTeam'), ('" + fab + "', false, '2026-11-02T10:00:00Z', '2026-11-03T10:00:00Z', 'ServiceNowCustomer')");
            var report = work.Report(fab, "2026-12-01", "2026-12-24"); var now = Json.Dict(report, "tickets"); var was = Json.Dict(report, "before");
            Check("a report's numbers add up: open at the start, plus opened, less closed, is open at the end", Json.Int(now, "openStart") == 1 && Json.Int(now, "opened") == 2 && Json.Int(now, "closed") == 2 && Json.Int(now, "openEnd") == 1 && Json.Int(now, "byOrbit") == 1 && Json.Int(now, "byTeam") == 1);
            Check("the average and the middle time to fix, how long the open one has been open, and the same number of days before to compare", (double)now["mean"] == 8 && (double)now["median"] == 8 && (double)now["age"] == 14 && Json.Int(was, "opened") == 1 && Json.Int(was, "openStart") == 0);
            Check("how busy their tickets are, in days that count back from now", read(SamSyncCustomers.Tickets).All(x => x.Split('|').Length == 3));
            // Issue #682: unusual changes (db/156, the real script): acknowledge and snooze are saved with a log line, and nothing else can be changed
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "156_usage_anomalies.sql")));
            const string one = "aaaaaaaa-0000-4000-a000-000000000001", two = "aaaaaaaa-0000-4000-a000-000000000002";
            Do(owner, "INSERT INTO shared.usage_anomalies (id, account_id, source, metric, value, usual, low, high, reading_date, detected_on) SELECT x.id::uuid, '" + fab + "', 'SnowAtlas', x.metric, 80, 190, 180, 200, current_date, current_date FROM (VALUES ('" + one + "', 'devices_reporting'), ('" + two + "', 'devices_total')) x(id, metric)");
            Check("ORBIT reads the unusual changes nobody has dealt with", read(SamSyncCustomers.Alerts).Count == 2);
            Check("acknowledging and snoozing put them away, once", save("alertack", new object[] { "account", fab, "id", one }) == "" && save("alertsnooze", new object[] { "account", fab, "id", two, "days", 7 }) == "" && read(SamSyncCustomers.Alerts).Count == 0 && save("alertack", new object[] { "account", fab, "id", one }) == "again");
            Check("with who did it in the log", (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE action IN ('UsageAlertAcknowledged', 'UsageAlertSnoozed') AND actor_user_id IS NOT NULL") == 2);
            Check("and ORBIT can't rewrite what was found", cannot("UPDATE shared.usage_anomalies SET value = 0", "42501"));
            Check("every change is in the log with who did it, and never what was said", (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE action LIKE 'Journey%' AND actor_user_id IS NOT NULL") >= 7 && (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE diff_json::text LIKE '%about the move%'") == 0);
        }
    }

    static void Stored(NpgsqlDataSource owner, string asOrbit, string login)
    {
        Section("Reading the Snow Atlas readings the connector platform stored");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            Check("before the table can be read, there's simply nothing", StoredReadings.Read(orbit).Count == 0);
            Do(owner, @"CREATE TABLE shared.accounts (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), name text NOT NULL, archived_at timestamptz);
CREATE TABLE orbit.platform_checks (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid NOT NULL REFERENCES shared.accounts(id), source_platform text NOT NULL, checked_at timestamptz NOT NULL DEFAULT now(), detail_json jsonb NOT NULL DEFAULT '{}'::jsonb);
INSERT INTO shared.accounts (id, name) VALUES ('11111111-1111-1111-1111-111111111111', 'Northwind Ltd'), ('22222222-2222-2222-2222-222222222222', 'Fabrikam Ltd');
INSERT INTO shared.accounts (id, name, archived_at) VALUES ('33333333-3333-3333-3333-333333333333', 'Gone Ltd', now());
INSERT INTO orbit.platform_checks (account_id, source_platform, checked_at, detail_json) VALUES
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', '2026-12-14T07:00:00Z', '{""total"": 400, ""reporting"": 300}'),
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', '2026-12-15T07:00:00Z', '{""total"": 400, ""reporting"": 390}'),
 ('11111111-1111-1111-1111-111111111111', 'Aternity', '2026-12-16T07:00:00Z', '{""total"": 1}'),
 ('22222222-2222-2222-2222-222222222222', 'SnowAtlas', '2026-12-15T07:00:00Z', '[1, 2]'),
 ('33333333-3333-3333-3333-333333333333', 'SnowAtlas', '2026-12-15T07:00:00Z', '{""total"": 5}');
GRANT SELECT ON shared.accounts, orbit.platform_checks TO " + login);
            var all = StoredReadings.Read(orbit);
            var nw = all.FirstOrDefault(r => r.Name == "Northwind Ltd");
            Check("each customer's latest Snow Atlas reading comes back, with when it was read", all.Count == 1 && nw != null && Json.Int(nw.Reading, "reporting") == 390
                && nw.CheckedAt == new DateTime(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc) && nw.CheckedAt.Kind == DateTimeKind.Utc && Guid.TryParse(nw.CheckId, out _));
            Check("not another platform's, an archived customer's, or one that isn't a JSON object", !all.Any(r => r.Name == "Gone Ltd" || r.Name == "Fabrikam Ltd"));
        }
    }

    // Issue #548: licence drift from db/128 itself, so the view and its grant are the real ones. Runs after Unsent, which makes shared.platform_connections, and Papers, which makes role_orbit_api
    static void Drift(NpgsqlDataSource owner, string asOrbit)
    {
        Section("Licence drift next to the score");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            Check("before db/128 the readings still come, with no drift", StoredReadings.Read(orbit).Single().LicenceDrift.Count == 0);
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "db", "128_licence_positions.sql"))) folder = folder.Parent;
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "128_licence_positions.sql")));
            Do(owner, @"INSERT INTO shared.licence_positions (account_id, source, publisher, snapshot_date, licences_owned, licences_required, shortfall) VALUES
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', 'Contoso Software', '2026-11-10', 100, 105, 5),
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', 'Contoso Software', '2026-12-01', 100, 108, 8),
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', 'Contoso Software', '2026-12-15', 100, 130, 30),
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', 'Litware', '2026-12-01', 50, 40, 0),
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', 'Litware', '2026-12-15', 50, 45, 0),
 ('11111111-1111-1111-1111-111111111111', 'SnowAtlas', 'Gone Publisher', '2026-12-01', 10, 20, 10),
 ('22222222-2222-2222-2222-222222222222', 'SnowAtlas', 'Contoso Software', '2026-11-01', 10, 20, 10),
 ('22222222-2222-2222-2222-222222222222', 'SnowAtlas', 'Contoso Software', '2026-12-15', 10, 12, 2)");
            var drift = StoredReadings.Read(orbit).Single().LicenceDrift;
            Check("a publisher whose shortfall grew shows, against the one about four weeks before", drift.Count == 1 && Json.Str(drift[0], "publisher") == "Contoso Software"
                && Json.Int(drift[0], "shortfall") == 30 && Json.Int(drift[0], "was") == 5 && Json.Str(drift[0], "since") == "2026-11-10");
            Check("not one with no shortfall, one gone from the newest reading, or one getting better", !StoredReadings.ReadDrift(orbit).ContainsKey("22222222-2222-2222-2222-222222222222"));
            bool refused = false; try { Do(orbit, "SELECT * FROM shared.licence_positions"); } catch (PostgresException e) { refused = e.SqlState == "42501"; }
            Check("ORBIT can read the drift but not the positions themselves", refused);
        }
    }

    // Issue #553: NPS and CSAT from db/138 itself, so the view and its grant are the real ones. Runs after Drift (Unsent makes shared.contacts, Papers role_orbit_api)
    static void Surveys(NpgsqlDataSource owner, string asOrbit)
    {
        Section("Customer feedback next to the score");
        using (var orbit = NpgsqlDataSource.Create(asOrbit))
        {
            Check("before db/138 the readings still come, with no feedback", StoredReadings.Read(orbit).Single().Surveys == null);
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "db", "138_contact_surveys.sql"))) folder = folder.Parent;
            Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", "138_contact_surveys.sql")));
            Do(owner, @"INSERT INTO shared.contacts (id, account_id, full_name) VALUES ('33333333-3333-3333-3333-333333333331', '11111111-1111-1111-1111-111111111111', 'Pat Promoter'),
 ('33333333-3333-3333-3333-333333333332', '11111111-1111-1111-1111-111111111111', 'Dee Detractor');
INSERT INTO shared.contact_survey_responses (contact_id, survey_type, score, responded_on) VALUES
 ('33333333-3333-3333-3333-333333333331', 'NPS', 10, current_date - 3), ('33333333-3333-3333-3333-333333333331', 'NPS', 9, current_date - 30),
 ('33333333-3333-3333-3333-333333333332', 'NPS', 2, current_date - 10), ('33333333-3333-3333-3333-333333333332', 'NPS', 0, current_date - 400),
 ('33333333-3333-3333-3333-333333333332', 'CSAT', 4, current_date - 10), ('33333333-3333-3333-3333-333333333331', 'CSAT', 5, current_date - 3)");
            var s = StoredReadings.Read(orbit).Single().Surveys;
            Check("the customer's NPS over 12 months and CSAT come with the reading", s != null && Json.Int(s, "npsAnswers") == 3 && Json.Int(s, "nps") == 33
                && Json.Int(s, "csatAnswers") == 2 && Math.Abs(Convert.ToDouble(s["csat"]) - 4.5) < 0.001);
            bool refused = false; try { Do(orbit, "SELECT * FROM shared.contact_survey_responses"); } catch (PostgresException e) { refused = e.SqlState == "42501"; }
            Check("ORBIT can read the summary but not the answers themselves", refused);
        }
    }

    // Owner decision H(b): a customer's platforms changed in ORBIT are their SAMSync products. Runs after Moved. Only the parts used. KEEP IN STEP with db/002
    static void Platforms(NpgsqlDataSource owner, string asOrbit, string login)
    {
        Section("Platforms as SAMSync's products");
        Do(owner, @"CREATE TABLE shared.products (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), product_name text NOT NULL UNIQUE, is_connector boolean NOT NULL DEFAULT false, archived_at timestamptz);
CREATE TABLE shared.account_products (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid NOT NULL REFERENCES shared.accounts(id), product_id uuid NOT NULL REFERENCES shared.products(id),
 created_by_user_id uuid, updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid, archived_at timestamptz);
CREATE TABLE shared.account_identifiers (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid REFERENCES shared.accounts(id), identifier_type text NOT NULL, mapping_status text NOT NULL DEFAULT 'Mapped', archived_at timestamptz);
INSERT INTO shared.products (product_name, is_connector) VALUES ('Snow Atlas Core', false), ('Snow Atlas Connector', true), ('Flexera One', false), ('Xensam', false);
INSERT INTO shared.account_products (account_id, product_id) SELECT '22222222-2222-2222-2222-222222222222', id FROM shared.products WHERE product_name = 'Xensam';
GRANT SELECT ON shared.products, shared.account_identifiers TO " + login + "; GRANT SELECT, INSERT, UPDATE ON shared.account_products TO " + login);
        using (var db = PostgresWork.Open(asOrbit))
        {
            var work = new PostgresWork(db); work.Read(); int n = 100;
            Func<string, List<string>, string> save = (customer, plats) =>
            {
                try { work.Write("{\"n\": " + (++n) + "}", new[] { new Done { Who = "samsync:" + One(owner, "SELECT id FROM shared.users WHERE full_name = 'Kim Test'"), Name = "Kim", Action = "Saved", What = "Saved", Customer = customer, Shared = new SharedChange { Plats = plats } } }); return ""; }
                catch (NotShared e) { work.Read(); return e.Message; }
            };
            const string Has = "SELECT string_agg(p.product_name, ',' ORDER BY p.product_name) FROM shared.account_products ap JOIN shared.products p ON p.id = ap.product_id WHERE ap.account_id = '22222222-2222-2222-2222-222222222222' AND ap.archived_at IS NULL";
            Check("a platform added gets SAMSync's product for it, never a connector, and one taken off is archived", save("Fabrikam Ltd", new List<string> { "Snow Atlas", "Flexera One" }) == "" && (string)One(owner, Has) == "Flexera One,Snow Atlas Core"
                && (long)One(owner, "SELECT count(*) FROM shared.account_products WHERE archived_at IS NOT NULL") == 1);
            Check("saving the same again changes nothing", save("Fabrikam Ltd", new List<string> { "Flexera One", "Snow Atlas" }) == "" && (long)One(owner, "SELECT count(*) FROM shared.account_products") == 3);
            Check("a platform SAMSync has no product for is refused, and nothing is saved", save("Fabrikam Ltd", new List<string> { "Aternity" }).Contains("no product for Aternity") && (string)One(owner, Has) == "Flexera One,Snow Atlas Core");
            Do(owner, "INSERT INTO shared.account_identifiers (account_id, identifier_type) VALUES ('22222222-2222-2222-2222-222222222222', 'snow_atlas_tenant_id')");
            Check("one that comes from an ID SAMSync keeps can't be taken off here", save("Fabrikam Ltd", new List<string> { "Flexera One" }).Contains("comes from an ID kept in Sync") && (string)One(owner, Has) == "Flexera One,Snow Atlas Core");
            Do(owner, "INSERT INTO shared.platform_connections (account_id, platform_type) VALUES ('22222222-2222-2222-2222-222222222222', 'FlexeraCCO'), (NULL, 'SnowSLM'); INSERT INTO shared.platform_connections (account_id, platform_type, archived_at) VALUES ('22222222-2222-2222-2222-222222222222', 'Aternity', now())");
            Check("a customer's own connection in the admin console counts, but not a shared or removed one", (string)One(owner, "SELECT string_agg(x.id || '=' || x.kind, ',') FROM (" + SamSyncCustomers.Connected + ") x(id, kind)") == "22222222-2222-2222-2222-222222222222=FlexeraCCO");
            Check("a connected platform needs no product to be kept, and can't be taken off here", save("Fabrikam Ltd", new List<string> { "Flexera One", "Snow Atlas", "Flexera CCO" }) == "" && save("Fabrikam Ltd", new List<string> { "Flexera One", "Snow Atlas" }).Contains("Flexera CCO is connected in the admin console") && (string)One(owner, Has) == "Flexera One,Snow Atlas Core");

            // Several platforms per customer (db/161), which ORBIT saves once db/165 has run
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "db", "165_orbit_saves_platforms.sql"))) folder = folder.Parent;
            Do(owner, "ALTER TABLE samsync.account_profiles ADD COLUMN IF NOT EXISTS platform_lookup_id uuid, ADD COLUMN IF NOT EXISTS platform_location_lookup_id uuid;"
                + " INSERT INTO samsync.lookup_catalog (category, code, display_name) VALUES ('Platform', 'snow_atlas', 'Snow Atlas'), ('Platform', 'xensam', 'Xensam'), ('Platform', 'dex', 'Dex'), ('Platform', 'zluri', 'Zluri'), ('PlatformLocation', 'uk_south', 'UK South')");
            foreach (var script in new[] { "161_account_platforms.sql", "165_orbit_saves_platforms.sql" }) Do(owner, File.ReadAllText(Path.Combine(folder.FullName, "db", script)));
            const string Northwind = "'11111111-1111-1111-1111-111111111111'";
            var first = (string)One(owner, "SELECT name FROM shared.accounts WHERE id = " + Northwind);
            Do(owner, "INSERT INTO samsync.account_profiles (account_id) VALUES (" + Northwind + ") ON CONFLICT DO NOTHING; UPDATE samsync.account_profiles SET platform_lookup_id = (SELECT id FROM samsync.lookup_catalog WHERE code = 'snow_atlas'),"
                + " platform_location_lookup_id = (SELECT id FROM samsync.lookup_catalog WHERE code = 'uk_south') WHERE account_id = " + Northwind + "; INSERT INTO samsync.account_platforms (account_id, platform) VALUES (" + Northwind + ", 'Dex'), (" + Northwind + ", 'Zluri')");
            const string Rows = "SELECT COALESCE(string_agg(platform || CASE WHEN is_main THEN '*' ELSE '' END, ',' ORDER BY platform), '') FROM samsync.account_platforms WHERE account_id = " + Northwind;
            const string Main = "SELECT COALESCE((SELECT display_name FROM samsync.lookup_catalog c WHERE c.id = p.platform_lookup_id), '') FROM samsync.account_profiles p WHERE p.account_id = " + Northwind;
            Check("platforms listed in Sync save unchanged, with no product needed", save(first, new List<string> { "Snow Atlas", "Aternity", "Zluri" }) == "" && (string)One(owner, Rows) == "Dex,Snow Atlas*,Zluri");
            var said = save(first, new List<string> { "Aternity", "Xensam" });
            Check("one taken off in ORBIT is gone from Sync, and another becomes the main one", said == "" && (string)One(owner, Rows) == "Dex*,Xensam" && (string)One(owner, Main) == "Dex");
            Check("Zluri is taken", save(first, new List<string> { "Aternity", "Xensam", "Zluri" }) == "" && (string)One(owner, Rows) == "Dex*,Xensam,Zluri");
            Check("a name that isn't a platform is refused, and nothing is saved", save(first, new List<string> { "Nonsense" }).Contains("no platform called Nonsense") && (string)One(owner, Rows) == "Dex*,Xensam,Zluri");
            Check("taking them all off leaves none, main or otherwise", save(first, new List<string>()) == "" && (string)One(owner, Rows) == "" && (string)One(owner, Main) == "");
            Check("and the first one added is the main one", save(first, new List<string> { "Xensam" }) == "" && (string)One(owner, Rows) == "Xensam*" && (string)One(owner, Main) == "Xensam");
        }
        // Issue #435: a Snow Atlas licence that has ended (account_products.ended_at, db/073) isn't listed, and the feed still works before db/073
        string feed = "SELECT string_agg(x.name, ',' ORDER BY x.name) FROM (" + SamSyncCustomers.Products + ") x(id, name) WHERE x.id = '22222222-2222-2222-2222-222222222222'";
        Check("the customer feed reads products before db/073 has added ended_at", (string)One(owner, feed) == "Flexera One,Snow Atlas Core");
        Do(owner, "ALTER TABLE shared.account_products ADD COLUMN ended_at timestamptz; UPDATE shared.account_products SET ended_at = now() WHERE archived_at IS NULL AND product_id = (SELECT id FROM shared.products WHERE product_name = 'Snow Atlas Core')");
        Check("and leaves out an ended Snow Atlas licence once it has", (string)One(owner, feed) == "Flexera One");
    }

    // F2 (issue #24): ORBIT's scores go on each account's row in orbit.account_metrics_daily (db/060), and a rename in SAMSync keeps them. Runs after the others that read the workspace: it saves it
    static void Scored(NpgsqlDataSource owner, string asOrbit, string login)
    {
        Section("Scores kept by account");
        using (var db = PostgresWork.Open(asOrbit))
        {
            Check("before db/060, there are no tables of ORBIT's own, and the saved work is used", new PostgresWork(db).ReadOwned() == null);
            // Only the parts used. KEEP IN STEP with db/002 and db/060
            Do(owner, @"CREATE TABLE orbit.account_metrics_daily (id uuid PRIMARY KEY DEFAULT gen_random_uuid(), account_id uuid NOT NULL REFERENCES shared.accounts(id), metric_date date NOT NULL, source_platform text NOT NULL,
total_device_count int NOT NULL DEFAULT 0, tech_health_score numeric(5,2), breakdown_json jsonb NOT NULL DEFAULT '{}'::jsonb, health_json jsonb, UNIQUE (account_id, metric_date, source_platform));
CREATE TABLE orbit.account_settings (account_id uuid PRIMARY KEY REFERENCES shared.accounts(id), target_pct int, reporting_days int, logo_png text, updated_by_user_id uuid, updated_at timestamptz NOT NULL DEFAULT now());
CREATE TABLE orbit.intel_service (account_id uuid NOT NULL REFERENCES shared.accounts(id), month text NOT NULL, record jsonb NOT NULL, updated_at timestamptz NOT NULL DEFAULT now(), updated_by_user_id uuid, PRIMARY KEY (account_id, month));
INSERT INTO shared.accounts (name) VALUES ('Pair Ltd'), ('Pair Ltd');
INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform, total_device_count, breakdown_json) VALUES ('11111111-1111-1111-1111-111111111111', '2026-12-15', 'SnowAtlas', 400, '{""platformCheckId"": ""p""}');
GRANT SELECT, INSERT, UPDATE ON orbit.account_metrics_daily, orbit.account_settings TO " + login + "; GRANT SELECT, INSERT, UPDATE, DELETE ON orbit.intel_service TO " + login);
            Do(owner, "DELETE FROM orbit.configurations WHERE config_key = 'orbit.workspace'");   // Moved leaves only part of one: start afresh
            var readings = StoredReadings.Read(db);
            Check("each stored reading says which SAMSync account it's for", readings.Count == 1 && readings[0].AccountId == "11111111-1111-1111-1111-111111111111");
            var store = new OrbitStore(new PostgresWork(db), "samsync");
            int n = store.TakeStored(readings, new OrbitEngine(Path.Combine(AppContext.BaseDirectory, "engine")).ScoreStored, new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc));
            Check("a scored reading lands on the account's row for the day, which keeps the pipeline's counts", n == 1 && (string)One(owner,
                "SELECT total_device_count || '|' || (breakdown_json->>'platformCheckId') || '|' || (tech_health_score IS NOT NULL) || '|' || (health_json->>'name') FROM orbit.account_metrics_daily WHERE metric_date = '2026-12-15'") == "400|p|true|Northwind Ltd");
            Check("and nothing about it goes in the log", (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE action IS NULL OR action = ''") == 0);
            Do(owner, "UPDATE shared.accounts SET name = 'Northwind Group' WHERE name = 'Northwind Ltd'");
            var owned = new PostgresWork(db).ReadOwned();
            Check("renamed in SAMSync, the score and its history come back under the new name", Json.Dict(owned, "health").ContainsKey("Northwind Group") && !Json.Dict(owned, "health").ContainsKey("Northwind Ltd")
                && Json.List(Json.Dict(owned, "history"), "Northwind Group").Count == 1);
            var day0 = Json.List(Json.Dict(owned, "history"), "Northwind Group")[0];
            Check("with each part's points from that day's saved health, so the page can say what moved the score (#546)", Json.Dict(day0, "p") != null && Json.Dict(day0, "p").ContainsKey("coverage")
                && Json.Str(Json.Dict(day0, "n"), "coverage").Contains("devices reporting"));

            // F3: a target, logo and SAM Intelligence month round-trip through ORBIT's tables by account
            var work = new PostgresWork(db); string blob = work.Read().Single();
            Func<string, string, string, Done> own = (store, value, health) => new Done { Action = "Saved", What = "a test", Customer = "Northwind Group", Own = new OwnChange { Store = store, Value = value, Health = health } };
            work.Write(blob, new[] { own("rules", "{\"target\":80,\"days\":14}", "{\"score\":55,\"target\":80}"), own("logos", "\"data:image/png;base64,AAAA\"", null),
                own("service", "{\"m\":\"2026-11\",\"did\":{}}", null), own("service", "{\"m\":\"2026-12\",\"did\":{}}", null) });
            owned = work.ReadOwned();
            Check("each is kept on the account, the latest month is the one given back, and SAMSync's reading has the new target",
                Json.Int(Json.Dict(Json.Dict(owned, "rules"), "Northwind Group"), "target") == 80 && Json.Int(Json.Dict(Json.Dict(owned, "rules"), "Northwind Group"), "days") == 14
                && (string)Json.Dict(owned, "logos")["Northwind Group"] == "data:image/png;base64,AAAA" && Json.Str(Json.Dict(Json.Dict(owned, "service"), "Northwind Group"), "m") == "2026-12"
                && (string)One(owner, "SELECT health_json->>'target' FROM orbit.account_metrics_daily WHERE metric_date = '2026-12-15'") == "80");
            work.Write(blob, new[] { own("rules", null, null), own("logos", "\"\"", null), own("service", null, null) });
            owned = work.ReadOwned();
            Check("and each can be cleared", Json.Dict(owned, "rules").Count == 0 && Json.Dict(owned, "logos").Count == 0 && Json.Dict(owned, "service").Count == 0);
            bool refused = false; try { work.Write(blob, new[] { new Done { Action = "Saved", What = "a test", Customer = "Pair Ltd", Own = new OwnChange { Store = "logos", Value = "\"\"" } } }); } catch (NotShared) { refused = true; }
            Check("a name two SAMSync customers share saves nothing", refused && (long)One(owner, "SELECT count(*) FROM orbit.account_settings s JOIN shared.accounts a ON a.id = s.account_id WHERE a.name = 'Pair Ltd'") == 0);

            // F4: review packs come back from shared.document_snapshots, What's New from SAMSync's preferences, and team colours from their own row
            Do(owner, @"CREATE TABLE shared.user_preferences (user_id uuid PRIMARY KEY REFERENCES shared.users(id) ON DELETE CASCADE, dashboard_prefs_json jsonb NOT NULL DEFAULT '{}'::jsonb, updated_at timestamptz NOT NULL DEFAULT now());
GRANT SELECT, INSERT, UPDATE ON shared.user_preferences TO " + login + "; GRANT DELETE ON shared.document_snapshots TO " + login + "; DELETE FROM shared.document_snapshots;");
            var pat = new Visitor { Id = "samsync:" + Person(owner, "pat@softcat.example", "Pat Admin", pw), Email = "pat@softcat.example", Name = "Pat Admin", Role = "Admin", Team = "SAM Technical" };
            Func<OrbitStore, object[], Answer> ask = (st, q) => new Answer(st.Handle(Json.Write(With(q)), pat));
            var first = new OrbitStore(new PostgresWork(db), "samsync"); string token = ask(first, new object[] { "op", "enter" }).Text("token");
            var pack = With("score", 72, "to", 90, "target", 70, "parts", new[] { With("name", "Connectors", "note", "2 of 3", "now", 33, "then", 100) }, "plan", new object[0], "facts", new[] { With("label", "Connectors working", "now", "2 of 3", "then", "3 of 3") });
            var made = ask(first, new object[] { "op", "pack.save", "token", token, "key", "Northwind Group", "pack", pack });
            var briefs = made["packs"] as System.Collections.IList; string packId = briefs == null || briefs.Count == 0 ? "" : Json.Str(briefs[0] as Dictionary<string, object>, "id");
            Check("a review pack is filed in the shared documents", made.Ok && made.Yes("filed") && packId != "");
            Check("news seen is kept with the person's SAMSync preferences", ask(first, new object[] { "op", "news.seen", "token", token, "seen", "2026-12-20-new" }).Ok
                && (string)One(owner, "SELECT dashboard_prefs_json->>'orbitNewsSeen' FROM shared.user_preferences") == "2026-12-20-new");
            Check("team colours are kept in their own row", ask(first, new object[] { "op", "save", "token", token, "store", "looks", "key", "tech", "value", With("c", "#112233", "c2", "#445566", "fl", 1, "sp", 1) }).Ok
                && ((string)One(owner, "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.team_looks'")).Contains("#112233"));
            string blobNow = (string)One(owner, "SELECT value_json->'work'->'packs'::text FROM orbit.configurations WHERE config_key = 'orbit.workspace'");
            Check("and the saved work doesn't keep the pack or the person", !(blobNow ?? "").Contains("Connectors") && !((string)One(owner, "SELECT value_json->'work'->>'people' FROM orbit.configurations WHERE config_key = 'orbit.workspace'") ?? "").Contains("Pat Admin"));
            var later = new OrbitStore(new PostgresWork(db), "samsync"); var back = ask(later, new object[] { "op", "enter" }); token = back.Text("token");
            Check("after a restart: the pack opens from the shared documents, news seen and the colours come back", ask(later, new object[] { "op", "pack.open", "token", token, "key", "Northwind Group", "id", packId }).Text("html").Contains("Connectors working")
                && back.Text("me", "newsSeen") == "2026-12-20-new" && ask(later, new object[] { "op", "sync", "token", token, "rev", 0 }).Text("data", "looks", "tech", "c") == "#112233");

            // SnowSLM readings score and persist under source_platform = 'SnowSLM', and db/145 exposes both platforms
            Do(owner, @"INSERT INTO shared.accounts (id, name) VALUES ('44444444-4444-4444-4444-444444444444', 'Contoso SLM Ltd');
INSERT INTO orbit.platform_checks (account_id, source_platform, checked_at, detail_json) VALUES
 ('44444444-4444-4444-4444-444444444444', 'SnowSLM', '2026-12-16T08:00:00Z', '{""platform"": ""Snow License Manager"", ""total"": 250, ""reporting"": 225, ""reportingDays"": 7, ""seen"": {""7"": 225}, ""newestScan"": ""2026-12-16T07:00:00Z"", ""agents"": {""7.0"": 225}, ""errors"": {}}');
INSERT INTO orbit.account_metrics_daily (account_id, metric_date, source_platform, total_device_count, breakdown_json) VALUES
 ('44444444-4444-4444-4444-444444444444', '2026-12-16', 'SnowSLM', 250, '{""platformCheckId"": ""slm""}');");
            var withSlm = StoredReadings.Read(db);
            var slmReading = withSlm.FirstOrDefault(r => r.Name == "Contoso SLM Ltd");
            Check("SnowSLM readings come back with source_platform = SnowSLM", slmReading != null && slmReading.SourcePlatform == "SnowSLM");
            int scoredSlm = later.TakeStored(withSlm, new OrbitEngine(Path.Combine(AppContext.BaseDirectory, "engine")).ScoreStored, new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc));
            var ownedSlm = new PostgresWork(db).ReadOwned();
            Check("a scored SnowSLM reading lands on its SnowSLM daily row and keeps device counts", scoredSlm == 1
                && (string)One(owner, "SELECT total_device_count || '|' || (tech_health_score IS NOT NULL) || '|' || (health_json->>'sourcePlatform') || '|' || (health_json->>'platform') FROM orbit.account_metrics_daily WHERE account_id = '44444444-4444-4444-4444-444444444444' AND metric_date = '2026-12-16' AND source_platform = 'SnowSLM'") == "250|true|SnowSLM|Snow License Manager"
                && Json.Dict(ownedSlm, "health").ContainsKey("Contoso SLM Ltd") && Json.List(Json.Dict(ownedSlm, "history"), "Contoso SLM Ltd").Count == 1);
            var repoFolder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(repoFolder.FullName, "db", "145_orbit_indicators_snow_slm.sql"))) repoFolder = repoFolder.Parent;
            Do(owner, File.ReadAllText(Path.Combine(repoFolder.FullName, "db", "145_orbit_indicators_snow_slm.sql")));
            Check("db/145 exposes both SnowAtlas and SnowSLM in orbit.account_indicators and orbit.account_score_history",
                (long)One(owner, "SELECT count(*) FROM orbit.account_indicators WHERE customer_name IN ('Northwind Group', 'Contoso SLM Ltd')") == 2
                && (long)One(owner, "SELECT count(*) FROM orbit.account_score_history WHERE customer_name IN ('Northwind Group', 'Contoso SLM Ltd')") == 2);
        }
    }

    static Guid Person(NpgsqlDataSource db, string email, string fullName, string pass, bool mustChange = false, string role = "Admin", string team = "SAM Technical")
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        string hash = "pbkdf2-sha256$310000$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(pass, salt, 310000, HashAlgorithmName.SHA256, 32));
        using (var c = db.CreateCommand("WITH u AS (INSERT INTO shared.users (full_name, email, app_role, team_name) VALUES (@n, @e::citext, @r, @t) RETURNING id) INSERT INTO shared.local_credentials (user_id, password_hash, must_change_password) SELECT id, @h, @m FROM u RETURNING user_id"))
        {
            c.Parameters.AddWithValue("n", fullName); c.Parameters.AddWithValue("e", email); c.Parameters.AddWithValue("h", hash); c.Parameters.AddWithValue("m", mustChange); c.Parameters.AddWithValue("r", role); c.Parameters.AddWithValue("t", team);
            return (Guid)c.ExecuteScalar();
        }
    }

    static void Saving(NpgsqlDataSource owner, string asOrbit)
    {
        Section("Saving in the shared database");
        using (var db = PostgresWork.Open(asOrbit))
        {
            var one = new PostgresWork(db); Check("an empty database is a fresh start", one.Read().Count == 0);
            var two = new PostgresWork(db); two.Read();
            one.Write("{\"a\":1}"); Check("what's saved comes back", new PostgresWork(db).Read().Single().Replace(" ", "") == "{\"a\":1}");
            Func<PostgresWork, bool> stopped = w => { try { w.Write("{\"a\":9}"); return false; } catch (SavedElsewhere) { return true; } };
            Check("a second copy can't start afresh over the top", stopped(two));
            two.Read(); two.Write("{\"a\":2}"); Check("or undo what another has just saved", stopped(one));
            Check("the old ORBIT's settings in the same table are left alone", (string)One(owner, "SELECT value_json->>'old' FROM orbit.configurations WHERE config_key = 'orbit.engagement'") == "orbit");
            Do(owner, "UPDATE orbit.configurations SET value_json = '{\"odd\":1}' WHERE config_key = 'orbit.workspace'");
            var store = new OrbitStore(new PostgresWork(db)); raw = store.Handle("{\"op\":\"status\"}");
            Check("a damaged row stops ORBIT, rather than starting empty", new Answer(raw).Code == "broken" && (string)One(owner, "SELECT value_json->>'odd' FROM orbit.configurations WHERE config_key = 'orbit.workspace'") == "1");
            Do(owner, "DELETE FROM orbit.configurations WHERE config_key = 'orbit.workspace'");
            Check("and it carries on once that's put right", new Answer(store.Handle("{\"op\":\"status\"}")).Ok);
        }
        using (var gone = PostgresWork.Open("Host=localhost;Port=1;Username=x;Timeout=2"))
        {
            raw = new OrbitStore(new PostgresWork(gone)).Handle("{\"op\":\"setup\",\"name\":\"Eve\",\"user\":\"eve\",\"pass\":\"three random words\"}");
            Check("no database means a polite no, never an empty ORBIT", new Answer(raw).Code == "broken");
        }
        using (var far = PostgresWork.Open("Host=db.example;Username=x;SSL Mode=Disable")) Check("a database on another computer is always encrypted", far.ConnectionString.Contains("SSL Mode=Require"));
    }

    static void Everything(NpgsqlDataSource owner, string asOrbit)
    {
        Guid kim = Person(owner, "kim@softcat.example", "Kim Test", pw), eve = Person(owner, "eve@softcat.example", "Eve Test", pw, false, "ReadOnly", "Delivery");
        Guid newbie = Person(owner, "new@softcat.example", "New Test", pw, true); Person(owner, "guess@softcat.example", "Guess Test", pw);
        var s = With("ORBIT_SIGNIN", "samsync", "ConnectionStrings__Default", asOrbit, "AUTH_SIGNING_KEY", signingKey, "ORBIT_ADMIN_SITE", "https://admin.example", "ORBIT_SAMSYNC_SITE", "https://samsync.example");
        Action<Action> open = run => WebTests.Open(s, () => { at = WebTests.Address; run(); });
        Section("Signing in with SAMSync's email and password");
        foreach (string missing in new[] { "ConnectionStrings__Default", "AUTH_SIGNING_KEY" })
        {
            var less = new Dictionary<string, object>(s); less.Remove(missing); less["ORBIT_DATA"] = TempFolder();
            WebTests.Open(less, () => { using (var r = http.Send(new HttpRequestMessage(HttpMethod.Get, WebTests.Address + "/northstar/index.html"))) Check("without " + missing + " ORBIT stays shut", (int)r.StatusCode == 503); });
        }
        var legacyOn = new Dictionary<string, object>(s) { ["AUTH_ACCEPT_LEGACY_SIGNATURES"] = "true" };
        WebTests.Open(legacyOn, () => { at = WebTests.Address; Check("with AUTH_ACCEPT_LEGACY_SIGNATURES=true, a cookie signed the old way still works", Ask(Bake(new Theirs(kim, "kim@softcat.example", DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()), signingKey, true), "op", "enter").Ok); });
        string kims = "", eves = "", token = "";
        open(() =>
        {
            var a = Ask(null, "op", "status"); Check("the page is told which sign-in to show", a.Ok && a.Text("outside") == "samsync" && !a.Yes("setup"));
            Check("nothing works without signing in", Ask(null, "op", "enter").Code == "signin" && Ask(null, "op", "sync", "token", "x").Code == "signin");
            a = SignIn("eve@softcat.example", pw); eves = cookie;
            Check("somebody in the admin console can open ORBIT, with the role and team it gives them", a.Ok && a.Yes("me", "view") && !a.Yes("me", "admin") && a.Text("me", "home") == "deliv");
            a = SignIn(" KIM@softcat.example ", pw); kims = cookie; token = a.Text("token");
            Check("the same email and password work here", a.Ok && a.Text("me", "name") == "Kim Test" && a.Yes("me", "admin") && a.Text("me", "console") == "https://admin.example/");
            Check("the cookie is kept from page code and other sites", setCookie.Contains("httponly", StringComparison.OrdinalIgnoreCase) && setCookie.Contains("secure", StringComparison.OrdinalIgnoreCase) && setCookie.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));
            var theirs = JsonSerializer.Deserialize<Theirs>(Convert.FromBase64String(Pad(kims.Split('.')[0])));
            Check("SAMSync can read ORBIT's cookie", theirs.UserId == kim && theirs.Email == "kim@softcat.example" && theirs.ExpiresAtUnix > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            // A cookie SAMSync has just issued: 8 hours, or 30 days with "remember me"
            long later = DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds();
            Check("and ORBIT can read SAMSync's", Ask(Bake(new Theirs(kim, "kim@softcat.example", later), signingKey), "op", "enter").Ok
                && Ask(Bake(new Theirs(kim, "kim@softcat.example", DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds(), true), signingKey), "op", "enter").Ok);
            Check("one signed the old way is refused by default", Ask(Bake(new Theirs(kim, "kim@softcat.example", later), signingKey, true), "op", "enter").Code == "signin");
            Check("a forged, changed, or run-out cookie is refused", Ask(Bake(new Theirs(kim, "kim@softcat.example", later), new string('k', 40)), "op", "enter").Code == "signin" && Ask(eves.Split('.')[0] + "." + kims.Split('.')[1], "op", "enter").Code == "signin"
                && Ask(Bake(new Theirs(kim, "kim@softcat.example", DateTimeOffset.UtcNow.AddSeconds(-1).ToUnixTimeSeconds()), signingKey), "op", "enter").Code == "signin" && Ask("rubbish", "op", "enter").Code == "signin" && Ask("a.b", "op", "enter").Code == "signin");
            Check("viewing SAMSync as somebody else doesn't work here", Ask(Bake(new Theirs(eve, "eve@softcat.example", later, false, kim, Guid.NewGuid()), signingKey), "op", "enter").Code == "signin");
            Check("somebody else's cookie can't use a stolen token", Ask(eves, "op", "sync", "token", token).Code == "signin" && Ask(kims, "op", "sync", "token", token).Ok);
            Check("a wrong password and an unknown email get the same answer", SignIn("kim@softcat.example", "nope").Text("error") == SignIn("nobody@softcat.example", "nope").Text("error") && raw.Contains("\"ok\":false"));
            Check("typing database code as an email does nothing", SignIn("' OR 1=1 --", pw).Code == "wrong");
            a = SignIn("new@softcat.example", pw); Check("a temporary password from the admin console asks for a new one, and doesn't let them in yet", !a.Ok && a.Code == "change" && cookie == "");
            Check("nor does a SAMSync cookie of theirs, until they've chosen their own (issue #12)", Ask(Bake(new Theirs(newbie, "new@softcat.example", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()), signingKey), "op", "enter").Code == "signin");
            string mine = "Mine-" + Guid.NewGuid().ToString("N"), stillTemp = "SELECT c.must_change_password FROM shared.local_credentials c JOIN shared.users u ON u.id = c.user_id WHERE u.email = 'new@softcat.example'";
            Func<string, string, Answer> swap = (temp, next) => Ask(null, "op", "signin", "email", "new@softcat.example", "pass", temp, "newPass", next);
            Check("a new password shorter than 12 characters is refused", swap(pw, "short-one").Code == "pass" && cookie == "" && (bool)One(owner, stillTemp));
            Check("as is one without a capital, a number or a special character", swap(pw, "long-but-weak-password").Text("error").Contains("a capital letter and a number") && swap(pw, "NoSpecialsHere123").Text("error").Contains("special character") && (bool)One(owner, stillTemp));
            Check("as is one containing their name or email", swap(pw, "Brand-New-Pass-1").Text("error").Contains("name or email") && (bool)One(owner, stillTemp));
            Check("as is keeping the temporary one", swap(pw, pw).Code == "pass" && cookie == "" && (bool)One(owner, stillTemp));
            Check("a wrong temporary password changes nothing", swap("nope", mine).Code == "wrong" && cookie == "" && (bool)One(owner, stillTemp));
            a = swap(pw, mine); Check("the right one swaps it for their own, and lets them in", a.Ok && a.Text("me", "name") == "New Test" && cookie != "" && !(bool)One(owner, stillTemp));
            // One SAMSync issues after the change (8 hours); an older one is signed out by the change
            Check("and then their SAMSync cookie works here too", Ask(Bake(new Theirs(newbie, "new@softcat.example", DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds(), SessionVersion: 1), signingKey), "op", "enter").Ok);
            Check("but not one from before it", Ask(Bake(new Theirs(newbie, "new@softcat.example", DateTimeOffset.UtcNow.AddHours(8).ToUnixTimeSeconds()), signingKey), "op", "enter").Code == "signin");
            Check("their own password now works, and the temporary one doesn't", SignIn("new@softcat.example", mine).Ok && SignIn("new@softcat.example", pw).Code == "wrong");
            Check("it's stored the way SAMSync stores it, so SAMSync accepts it too", ((string)One(owner, "SELECT c.password_hash FROM shared.local_credentials c JOIN shared.users u ON u.id = c.user_id WHERE u.email = 'new@softcat.example'")).StartsWith("pbkdf2-sha256$310000$"));
            Check("sending a new password again after that changes nothing", swap(mine, "Another-one-123456").Ok && SignIn("new@softcat.example", mine).Ok);
            Check("SAMSync's record shows the change, made through ORBIT", (long)One(owner, "SELECT count(*) FROM shared.audit_log l JOIN shared.users u ON u.id = l.actor_user_id WHERE l.source_app = 'orbit' AND l.action = 'PasswordChanged' AND u.email = 'new@softcat.example'") == 1);

            Section("Changing your password from ORBIT's menu");
            a = SignIn("new@softcat.example", mine); string news = cookie;
            Check("the switcher is told where SAMSync is", a.Text("me", "samsync") == "https://samsync.example/");
            string mine2 = "Again-" + Guid.NewGuid().ToString("N");
            Func<string, string, string, Answer> change = (c, old, next) => Ask(c, "op", "samsync.password", "old", old, "pass", next);
            Check("it needs you to be signed in", change(null, mine, mine2).Code == "signin" && change("rubbish", mine, mine2).Code == "signin");
            Check("a wrong current password changes nothing", change(news, "nope", mine2).Code == "wrong" && SignIn("new@softcat.example", mine).Ok);
            Check("the new one must pass the same rules", change(news, mine, "short-one").Code == "pass" && change(news, mine, "NoSpecialsHere123").Text("error").Contains("special character") && change(news, mine, "Brand-New-Pass-1").Text("error").Contains("name or email"));
            Check("and be different from the current one", change(news, mine, mine).Text("error").Contains("different"));
            string before = news; Thread.Sleep(6000); // past the 5 seconds of slack for clocks, so the old cookie counts as older
            Check("the right current password changes it", change(news, mine, mine2).Ok && cookie != "" && SignIn("new@softcat.example", mine2).Ok && SignIn("new@softcat.example", mine).Code == "wrong");
            a = SignIn("new@softcat.example", mine2); news = cookie;
            Check("and signs out every older session, but not the new one", Ask(before, "op", "enter").Code == "signin" && Ask(news, "op", "enter").Ok);
            Do(owner, "UPDATE shared.local_credentials c SET must_change_password = true FROM shared.users u WHERE u.id = c.user_id AND u.email = 'new@softcat.example'");
            Check("a temporary password set meanwhile in the admin console stops the cookie", Ask(news, "op", "enter").Code == "signin");
            Do(owner, "UPDATE shared.local_credentials c SET must_change_password = false FROM shared.users u WHERE u.id = c.user_id AND u.email = 'new@softcat.example'");
            Check("stored the way SAMSync stores it, and recorded", ((string)One(owner, "SELECT c.password_hash FROM shared.local_credentials c JOIN shared.users u ON u.id = c.user_id WHERE u.email = 'new@softcat.example'")).StartsWith("pbkdf2-sha256$310000$")
                && (long)One(owner, "SELECT count(*) FROM shared.audit_log l JOIN shared.users u ON u.id = l.actor_user_id WHERE l.source_app = 'orbit' AND l.action = 'PasswordChanged' AND u.email = 'new@softcat.example'") == 2);
            Check("the old password can't be used to change it again", change(news, mine, "Third-" + Guid.NewGuid().ToString("N")).Code == "wrong");
            var guesses = Enumerable.Range(0, 12).Select(i => Task.Run(() => { using (var ask = new HttpRequestMessage(HttpMethod.Post, at + "/api") { Content = new StringContent("{\"op\":\"signin\",\"email\":\"guess@softcat.example\",\"pass\":\"wrong" + i + "\"}", Encoding.UTF8, "application/json") }) using (http.Send(ask)) { } })).ToArray(); Task.WaitAll(guesses);
            Check("guessing locks the account, even 12 at once", (int)One(owner, "SELECT failed_attempts FROM shared.local_credentials c JOIN shared.users u ON u.id = c.user_id WHERE u.email = 'guess@softcat.example'") == 5 && SignIn("guess@softcat.example", pw).Text("error").Contains("15 minutes"));
            Check("SAMSync's record shows who signed in, through ORBIT", (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE source_app = 'orbit' AND action = 'LoginSuccess' AND actor_user_id = '" + kim + "'") == 1);

            Section("ORBIT next to SAMSync");
            string evesToken = Ask(eves, "op", "enter").Text("token"); Check("ReadOnly in the admin console can't change anything", Ask(eves, "op", "save", "token", evesToken, "store", "am", "key", "X Ltd", "value", "No").Code == "denied");
            Do(owner, "UPDATE shared.users SET app_role = 'Lead', team_name = 'FinOps' WHERE email = 'eve@softcat.example'");
            Check("a new role and team there work here straight away", Ask(eves, "op", "save", "token", evesToken, "store", "logos", "key", "W Ltd", "value", "").Ok && Ask(eves, "op", "sync", "token", evesToken).Text("me", "home") == "finops");
            Check("and what they did is in the shared log, under their name", (long)One(owner, "SELECT count(*) FROM shared.audit_log WHERE source_app = 'orbit' AND action = 'LogoSaved' AND actor_user_id = '" + eve + "' AND diff_json->>'customer' = 'W Ltd'") == 1);
            Do(owner, "REVOKE INSERT ON shared.audit_log FROM " + new NpgsqlConnectionStringBuilder(asOrbit).Username);
            Check("if it can't be logged, it isn't saved", Ask(eves, "op", "save", "token", evesToken, "store", "logos", "key", "Unlogged Ltd", "value", "").Code == "disk" && !((string)One(owner, "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.workspace'")).Contains("Unlogged"));
            Do(owner, "GRANT INSERT ON shared.audit_log TO " + new NpgsqlConnectionStringBuilder(asOrbit).Username);
            Check("work is saved in the database", Ask(kims, "op", "save", "token", token, "store", "service", "key", "X Ltd", "value", With("m", "2026-12", "did", With(), "own", With("Zoë £ 日本", With("done", "2026-12-01")), "next", "", "ws", null)).Ok && ((string)One(owner, "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.workspace'")).Contains("Zoë £ 日本"));
            Check("ORBIT connects to nothing itself: the admin console's connections do", Ask(kims, "op", "conn.save", "token", token, "name", "Adventure Works", "secret", "s-x").Code == "bad"
                && !((string)One(owner, "SELECT value_json::text FROM orbit.configurations WHERE config_key = 'orbit.workspace'")).Contains("s-x"));
            Do(owner, "UPDATE shared.users SET is_active = false WHERE email = 'eve@softcat.example'");
            Check("turned off in SAMSync means out of ORBIT at once", Ask(eves, "op", "enter").Code == "signin");
        });
        open(() =>
        {
            var a = Ask(kims, "op", "enter"); token = a.Text("token");
            Check("after a restart the work is still there, and so is the sign-in", a.Text("data", "service", "X Ltd", "own", "Zoë £ 日本", "done") == "2026-12-01");
            Check("and a page left open is told to come back in, not that it worked", Ask(kims, "op", "sync", "token", "from-before").Code == "signin");
            Ask(kims, "op", "signout"); Check("signing out clears the cookie", cookie == "" && setCookie.Contains("1970"));
            Check("and a copy of it stops working", Ask(kims, "op", "enter").Code == "signin");
        });
        // The same people later sign in with Microsoft instead
        using (var db = PostgresWork.Open(asOrbit))
        {
            var store = new OrbitStore(new PostgresWork(db), "microsoft"); var v = new Visitor { Id = "ms-kim", Email = "kim@softcat.example", Name = "Kim" };
            Check("moving to Microsoft sign-in later keeps everybody's account", new Answer(store.Handle("{\"op\":\"enter\"}", v)).Yes("me", "admin"));
            Check("and is tied to them from then on", new Answer(store.Handle("{\"op\":\"enter\"}", new Visitor { Id = "ms-other", Email = "kim@softcat.example" })).Code == "nobody");
        }
    }
    static string Pad(string s) { s = s.Replace('-', '+').Replace('_', '/'); return s.PadRight((s.Length + 3) / 4 * 4, '='); }
}
