-- =============================================================================
-- demo/demo_seed_servers.sql
-- A made-up server estate for the DEMO database only (apply-db.ps1 -Demo, after the other demo seeds), so Estate Health
-- and server health have something to show, and a tidy of a few odd-looking sample records from db/003. Names are obviously
-- made up. Same rules as demo_seed.sql: ids from fixed text, ON CONFLICT DO NOTHING, dates relative to the day it runs.
-- KEEP IN STEP: the server ids with DemoFeed.MadeUpServers (SamSync.Automation), which keeps them checking in.
-- =============================================================================

BEGIN;

DO $$
BEGIN
    IF current_database() NOT LIKE '%demo%' THEN
        RAISE EXCEPTION 'demo_seed_servers.sql only runs against a demo database, not %', current_database();
    END IF;
END $$;

-- ------------------------------------------------------------ Tidy db/003's sample records
UPDATE shared.accounts SET name = replace(name, ' (Dev)', ''), updated_at = now()
WHERE id IN ('33333333-3333-3333-3333-333333333101', '33333333-3333-3333-3333-333333333102', '33333333-3333-3333-3333-333333333103')
  AND name LIKE '% (Dev)';

-- The HOT sample customer had no level, date or reason
UPDATE samsync.account_profiles SET hot_level_code = 'Red'
WHERE account_id = '33333333-3333-3333-3333-333333333102' AND is_hot_customer AND hot_level_code IS NULL;
UPDATE samsync.hot_customer_periods
SET started_at = now() - interval '12 days', level_at_start = 'Red', started_by_user_id = '11111111-1111-1111-1111-111111111102',
    reason = 'Nightly data update stalled on the dedicated licence server'
WHERE account_id = '33333333-3333-3333-3333-333333333102' AND ended_at IS NULL AND reason IS NULL;

-- Renewals had no value, so the forecast read £0
UPDATE shared.account_renewals SET renewal_value = license_count * 14
WHERE renewal_value IS NULL
  AND (id IN ('79797979-7979-7979-7979-797979797101', '79797979-7979-7979-7979-797979797102')
       OR id IN (SELECT md5('demo-renewal-' || n)::uuid FROM generate_series(1, 18) n));

-- ------------------------------------------------------------ Servers
-- db/003's one server becomes the first of the set
UPDATE samsync.master_servers SET server_name = 'DEMO-SLM-01', updated_at = now()
WHERE id = '92929292-9292-9292-9292-929292929101' AND server_name = 'CAL-SLM-01.dev.internal';

CREATE TEMP TABLE demo_servers ON COMMIT DROP AS
SELECT v.n, CASE WHEN v.n = 1 THEN '92929292-9292-9292-9292-929292929101'::uuid ELSE md5('demo-server-' || v.n)::uuid END AS id,
       v.name, v.customer::uuid AS account_id, v.owner, v.purpose, v.hosting, v.spe, v.version, v.cpu_spec, v.ram, v.cpu, v.ram_used,
       v.hw, v.hw_note, v.app, v.app_note, v.rag, v.drives::jsonb AS drives, v.services::jsonb AS services,
       v.folders::jsonb AS folders, v.db::jsonb AS db, v.automations
FROM (VALUES
    (1, 'DEMO-SLM-01', '33333333-3333-3333-3333-333333333102', 'Softcat Owned', 'SLM', 'Dedicated', NULL::text,
     '9.36.0', '8 vCPU', 64, 72.0, 46.5,
     'Green', 'Sized for up to 10,000 devices', 'Green', 'Current supported release', 'Red',
     '[{"driveName":"C:","totalGb":200,"freeGb":86},{"driveName":"D:","totalGb":500,"freeGb":190}]',
     '[{"serviceName":"SnowLicenseManagerWeb","status":"Running"},{"serviceName":"SnowLicenseManagerUpdateService","status":"Stopped"},{"serviceName":"SnowLicenseManagerEventWarehouse","status":"Running"}]',
     '[{"path":"D:\\Snow\\DataUpdate\\Incoming","fileCount":640,"oldestFileAgeMinutes":95,"isErrorFolder":false,"status":"Amber"},{"path":"D:\\Snow\\DataUpdate\\Error","fileCount":3,"oldestFileAgeMinutes":200,"isErrorFolder":true,"status":"Green"}]',
     '{"reachable":true,"latencyMs":18,"status":"Green","databases":[{"name":"SnowLicenseManager","state":"ONLINE"},{"name":"SnowInventory","state":"ONLINE"}]}',
     'Data update job:Failed,Database backup:Success,Report distribution:Success'),
    (2, 'DEMO-SLM-02', '0bb17000-0000-4000-8000-000000000012', 'Softcat Owned', 'SLM', 'Dedicated', NULL,
     '9.36.0', '8 vCPU', 32, 41.0, 21.4,
     'Green', 'Meets the sizing guide', 'Green', 'Current supported release', 'Amber',
     '[{"driveName":"C:","totalGb":160,"freeGb":71},{"driveName":"D:","totalGb":400,"freeGb":48}]',
     '[{"serviceName":"SnowLicenseManagerWeb","status":"Running"},{"serviceName":"SnowLicenseManagerUpdateService","status":"Running"},{"serviceName":"SnowLicenseManagerEventWarehouse","status":"Running"}]',
     '[{"path":"D:\\Snow\\DataUpdate\\Incoming","fileCount":12,"oldestFileAgeMinutes":6,"isErrorFolder":false,"status":"Green"},{"path":"D:\\Snow\\DataUpdate\\Error","fileCount":2,"oldestFileAgeMinutes":310,"isErrorFolder":true,"status":"Green"}]',
     '{"reachable":true,"latencyMs":24,"status":"Green","databases":[{"name":"SnowLicenseManager","state":"ONLINE"},{"name":"SnowInventory","state":"ONLINE"}]}',
     'Data update job:Success,Database backup:Success,Report distribution:Success'),
    (3, 'DEMO-SLM-03', '0bb17000-0000-4000-8000-000000000014', 'Customer Owned', 'SLM', 'Dedicated', NULL,
     '9.36.0', '4 vCPU', 32, 28.0, 17.9,
     'Green', 'Meets the sizing guide', 'Green', 'Current supported release', 'Green',
     '[{"driveName":"C:","totalGb":150,"freeGb":92},{"driveName":"D:","totalGb":300,"freeGb":174}]',
     '[{"serviceName":"SnowLicenseManagerWeb","status":"Running"},{"serviceName":"SnowLicenseManagerUpdateService","status":"Running"},{"serviceName":"SnowLicenseManagerEventWarehouse","status":"Running"}]',
     '[{"path":"D:\\Snow\\DataUpdate\\Incoming","fileCount":4,"oldestFileAgeMinutes":3,"isErrorFolder":false,"status":"Green"}]',
     '{"reachable":true,"latencyMs":11,"status":"Green","databases":[{"name":"SnowLicenseManager","state":"ONLINE"}]}',
     'Data update job:Success,Database backup:Success'),
    (4, 'DEMO-SLM-04', '0bb17000-0000-4000-8000-000000000010', 'Softcat Owned', 'SLM', 'Dedicated', NULL,
     '9.36.0', '8 vCPU', 48, 35.0, 27.2,
     'Green', 'Meets the sizing guide', 'Green', 'Current supported release', 'Green',
     '[{"driveName":"C:","totalGb":160,"freeGb":88},{"driveName":"D:","totalGb":600,"freeGb":355}]',
     '[{"serviceName":"SnowLicenseManagerWeb","status":"Running"},{"serviceName":"SnowLicenseManagerUpdateService","status":"Running"},{"serviceName":"SnowLicenseManagerEventWarehouse","status":"Running"}]',
     '[{"path":"D:\\Snow\\DataUpdate\\Incoming","fileCount":27,"oldestFileAgeMinutes":11,"isErrorFolder":false,"status":"Green"}]',
     '{"reachable":true,"latencyMs":15,"status":"Green","databases":[{"name":"SnowLicenseManager","state":"ONLINE"},{"name":"SnowInventory","state":"ONLINE"}]}',
     'Data update job:Success,Database backup:Success,Report distribution:Success'),
    (5, 'DEMO-SPE2-APP-01', NULL, 'Softcat Owned', 'SLM', 'SPE', '2',
     '9.36.0', '16 vCPU', 96, 54.0, 61.8,
     'Green', 'Shared environment with headroom for two more customers', 'Green', 'Current supported release', 'Green',
     '[{"driveName":"C:","totalGb":200,"freeGb":104},{"driveName":"D:","totalGb":1000,"freeGb":430}]',
     '[{"serviceName":"SnowLicenseManagerWeb","status":"Running"},{"serviceName":"SnowLicenseManagerUpdateService","status":"Running"},{"serviceName":"SnowInventoryServer5","status":"Running"}]',
     '[{"path":"D:\\Snow\\Inventory\\Incoming","fileCount":143,"oldestFileAgeMinutes":14,"isErrorFolder":false,"status":"Green"},{"path":"D:\\Snow\\Inventory\\Error","fileCount":5,"oldestFileAgeMinutes":90,"isErrorFolder":true,"status":"Green"}]',
     NULL,
     'Data update job:Success,Index maintenance:Success'),
    (6, 'DEMO-SPE3-APP-01', NULL, 'Softcat Owned', 'SLM', 'SPE', '3',
     '9.34.1', '16 vCPU', 96, 47.0, 55.3,
     'Green', 'Shared environment within the sizing guide', 'Amber', 'One release behind: upgrade to 9.36 planned', 'Green',
     '[{"driveName":"C:","totalGb":200,"freeGb":97},{"driveName":"D:","totalGb":1000,"freeGb":512}]',
     '[{"serviceName":"SnowLicenseManagerWeb","status":"Running"},{"serviceName":"SnowLicenseManagerUpdateService","status":"Running"},{"serviceName":"SnowInventoryServer5","status":"Running"}]',
     '[{"path":"D:\\Snow\\Inventory\\Incoming","fileCount":88,"oldestFileAgeMinutes":9,"isErrorFolder":false,"status":"Green"}]',
     NULL,
     'Data update job:Success,Index maintenance:Success'),
    (7, 'DEMO-SPE2-DB-01', NULL, 'Softcat Owned', 'Snow DB', 'SPE', '2',
     'SQL Server 2022', '16 vCPU', 128, 38.0, 97.0,
     'Green', 'Memory and disk as recommended for the shared databases', 'Green', 'Supported SQL Server release', 'Green',
     '[{"driveName":"C:","totalGb":200,"freeGb":118},{"driveName":"E:","totalGb":2000,"freeGb":840},{"driveName":"L:","totalGb":500,"freeGb":310}]',
     '[{"serviceName":"MSSQLSERVER","status":"Running"},{"serviceName":"SQLSERVERAGENT","status":"Running"}]',
     '[]',
     '{"reachable":true,"latencyMs":7,"status":"Green","databases":[{"name":"SnowLicenseManager_A","state":"ONLINE"},{"name":"SnowLicenseManager_B","state":"ONLINE"},{"name":"SnowLicenseManager_C","state":"ONLINE"}]}',
     'Full backup:Success,Log backup:Success,Index maintenance:Success'),
    (8, 'DEMO-SIM-01', '0bb17000-0000-4000-8000-000000000018', 'Softcat Owned', 'SIM', 'Dedicated', NULL,
     '6.21.0', '4 vCPU', 16, 19.0, 7.4,
     'Green', 'Meets the sizing guide', 'Green', 'Current supported release', 'Green',
     '[{"driveName":"C:","totalGb":120,"freeGb":67}]',
     '[{"serviceName":"SnowIntegrationManager","status":"Running"}]',
     '[{"path":"C:\\ProgramData\\SnowSoftware\\SIM\\Outbox","fileCount":0,"oldestFileAgeMinutes":null,"isErrorFolder":false,"status":"Green"}]',
     NULL,
     'Connector sync:Success,Database backup:Success')
) AS v(n, name, customer, owner, purpose, hosting, spe, version, cpu_spec, ram, cpu, ram_used, hw, hw_note, app, app_note, rag, drives, services, folders, db, automations);

INSERT INTO samsync.master_servers (id, account_id, server_name)
SELECT id, account_id, name FROM demo_servers
ON CONFLICT DO NOTHING;

-- last_alerted_rag matches, so nothing is waiting to be alerted. A row already filled in is left as it is
UPDATE samsync.master_servers m
SET server_owner = s.owner, server_purpose = s.purpose, hosting_type = s.hosting, spe_environment = s.spe, app_version = s.version,
    operating_system = 'Windows Server 2022', cpu_spec = s.cpu_spec, ram_gb = s.ram,
    disk_storage_summary = (SELECT string_agg(d->>'driveName' || ' ' || (d->>'totalGb') || ' GB', ', ') FROM jsonb_array_elements(s.drives) d),
    backup_method = 'Druva', backup_frequency = CASE WHEN s.purpose = 'Snow DB' THEN 'Daily full, hourly logs' ELSE 'Daily' END,
    backup_retention_period = '30 days', hw_spec_rag = s.hw, hw_spec_comment = s.hw_note, app_version_rag = s.app,
    app_version_comment = s.app_note, monitor_rag = s.rag, last_alerted_rag = s.rag,
    overall_rag = CASE WHEN s.rag = 'Red' THEN 'Red' WHEN 'Amber' IN (s.rag, s.hw, s.app) THEN 'Amber' ELSE 'Green' END,
    latest_cpu_usage_pct = s.cpu, latest_ram_usage_gb = s.ram_used, drives_json = s.drives, services_json = s.services,
    folders_json = s.folders, database_json = s.db,
    automations_json = (SELECT jsonb_agg(jsonb_build_object('automationName', split_part(a, ':', 1), 'lastRunStatus', split_part(a, ':', 2),
                        'lastRunTime', to_char((CURRENT_DATE - 1) + time '02:00', 'YYYY-MM-DD"T"HH24:MI:SS"Z"'))) FROM unnest(string_to_array(s.automations, ',')) a),
    last_telemetry_at = now(), updated_at = now()
FROM demo_servers s
WHERE m.id = s.id AND m.last_telemetry_at IS NULL;

-- The customers each server holds, and SPE as a platform for those on a shared one
CREATE TEMP TABLE demo_server_customers ON COMMIT DROP AS
SELECT s.id AS server_id, s.account_id, NULL::text AS spe FROM demo_servers s WHERE s.account_id IS NOT NULL
UNION ALL
SELECT s.id, ('0bb17000-0000-4000-8000-' || lpad(c.n::text, 12, '0'))::uuid, s.spe
FROM demo_servers s JOIN (VALUES ('2', 9), ('2', 11), ('2', 13), ('3', 15), ('3', 16), ('3', 17)) c(spe, n) ON c.spe = s.spe;

INSERT INTO samsync.server_accounts (server_id, account_id)
SELECT c.server_id, c.account_id FROM demo_server_customers c
WHERE EXISTS (SELECT 1 FROM samsync.master_servers m WHERE m.id = c.server_id)
  AND EXISTS (SELECT 1 FROM shared.accounts a WHERE a.id = c.account_id)
ON CONFLICT DO NOTHING;

INSERT INTO samsync.account_platforms (account_id, platform, location)
SELECT DISTINCT c.account_id, 'SPE', c.spe FROM demo_server_customers c
WHERE c.spe IS NOT NULL AND EXISTS (SELECT 1 FROM shared.accounts a WHERE a.id = c.account_id)
ON CONFLICT DO NOTHING;

INSERT INTO samsync.monitor_servers (server_id, agent_version, interval_seconds, reported_at)
SELECT s.id, '2.1.57', 300, now() FROM demo_servers s
WHERE EXISTS (SELECT 1 FROM samsync.master_servers m WHERE m.id = s.id)
ON CONFLICT DO NOTHING;

-- 30 days of CPU and memory, a reading every six hours, busier in the day
INSERT INTO samsync.server_performance_logs (id, server_id, checked_in_at, cpu_usage_pct, ram_usage_gb)
SELECT md5('demo-perf-' || s.n || '-' || k)::uuid, s.id, now() - (k * 6 || ' hours')::interval,
       greatest(1, round(s.cpu + ((k * 7 + s.n * 3) % 11) - 5 - CASE WHEN k % 4 = 2 THEN 12 ELSE 0 END)),
       round(s.ram_used * (1 + (((k * 5 + s.n) % 9) - 4) / 100.0), 2)
FROM demo_servers s CROSS JOIN generate_series(0, 119) k
WHERE EXISTS (SELECT 1 FROM samsync.master_servers m WHERE m.id = s.id)
ON CONFLICT (id) DO NOTHING;

-- What the demo feed needs to keep them checking in (DemoFeed.CheckInServersAsync). Demo only: live never gets these
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_auto_engine') THEN
        GRANT SELECT, INSERT, DELETE ON samsync.server_performance_logs TO role_auto_engine;
        GRANT SELECT, UPDATE ON samsync.monitor_servers TO role_auto_engine;
    END IF;
END $$;

COMMIT;
