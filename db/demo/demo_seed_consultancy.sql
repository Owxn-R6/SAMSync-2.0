-- =============================================================================
-- demo/demo_seed_consultancy.sql
-- Issue #786: made-up consultancy work for the DEMO database only (apply-db.ps1 -Demo, after demo_seed.sql):
-- the made-up staff are made active again, SOW-led projects at each stage, and a little for Problems, notes,
-- Calendar, contract hours and account plans. Same rules as demo_seed.sql: ids from fixed text, ON CONFLICT
-- DO NOTHING, dates relative to the day it runs.
-- The tasks have the names, order and hours that SowRules.Tasks makes for the SOW lines; DemoSeedTests checks it.
-- Deploy the code that keeps the mirror off the made-up staff (DemoUserMirror) BEFORE running this.
-- Run earlier, the old mirror archives them again within minutes: run this file once more by hand after the deploy.
-- =============================================================================

BEGIN;

DO $$
BEGIN
    IF current_database() NOT LIKE '%demo%' THEN
        RAISE EXCEPTION 'demo_seed_consultancy.sql only runs against a demo database, not %', current_database();
    END IF;
END $$;

-- The old mirror copied them from live, where they are archived
UPDATE shared.users SET is_active = true, archived_at = NULL, updated_at = now()
WHERE id::text LIKE '11111111-1111-1111-1111-1111111111%' AND (NOT is_active OR archived_at IS NOT NULL);

-- A second SAM Technical person (a Lead), a Customer Journey Lead, and somebody who has left
INSERT INTO shared.users (id, full_name, email, app_role, team_name, specialties, is_active, archived_at)
VALUES
    (md5('demo-user-tech-lead')::uuid, 'Rowan Pike',   'rowan.pike@dev.example',   'Lead',       'SAM Technical',    'Migrations & Connectors', true,  NULL),
    (md5('demo-user-cjt-lead')::uuid,  'Noor Haddow',  'noor.haddow@dev.example',  'Lead',       'Customer Journey', 'Onboarding & Renewals',   true,  NULL),
    (md5('demo-user-leaver')::uuid,    'Frankie Vale', 'frankie.vale@dev.example', 'Consultant', 'SAM Technical',    'Deployment',              false, now() - interval '9 days')
ON CONFLICT DO NOTHING;

-- The same numbering as demo_seed.sql
CREATE TEMP TABLE demo_accounts ON COMMIT DROP AS
SELECT a.id, a.name, row_number() OVER (ORDER BY a.softcat_acct_code)::int AS n
FROM shared.accounts a
WHERE a.softcat_acct_code LIKE 'DEMO-ORBIT-%';

-- demo_seed.sql's projects had nobody managing them
UPDATE samsync.consultancy_projects p
SET cjt_user_id = CASE WHEN d.n % 2 = 0 THEN '11111111-1111-1111-1111-111111111105'::uuid ELSE md5('demo-user-cjt-lead')::uuid END
FROM demo_accounts d
WHERE p.id = md5('demo-project-' || d.n)::uuid AND p.cjt_user_id IS NULL;

-- db/003's one project: the same, and its status spelt as the app spells it
UPDATE samsync.consultancy_projects SET cjt_user_id = md5('demo-user-cjt-lead')::uuid, status_code = 'In Progress'
WHERE id = '90909090-9090-9090-9090-909090909101' AND cjt_user_id IS NULL;

-- ------------------------------------------------------------ SOW-led projects
-- k: 1 SOW in draft, 2 waiting for signature, 3 part way, 4 may run out of time, 5 finished, 6 second SOW version, 7 consultant left
CREATE TEMP TABLE sow_p ON COMMIT DROP AS
SELECT v.k, md5('demo-sow-project-' || v.k)::uuid AS id, d.id AS account_id, d.name || ' ' || v.label AS name, v.status, v.consultant, v.cjt,
       v.locked, v.waiting_on, v.age, md5('demo-contact-' || d.n)::uuid AS contact_id
FROM (VALUES
    (1,  1, 'Snow Atlas rollout',      'New',         '11111111-1111-1111-1111-111111111103'::uuid, '11111111-1111-1111-1111-111111111105'::uuid, false, '',                              3),
    (2,  2, 'Onboarding',              'In Progress', md5('demo-user-tech-lead')::uuid,             md5('demo-user-cjt-lead')::uuid,              false, 'the customer to sign the SOW', 10),
    (3,  4, 'Atlas implementation',    'In Progress', '11111111-1111-1111-1111-111111111103'::uuid, '11111111-1111-1111-1111-111111111105'::uuid, true,  '',                             30),
    (4,  5, 'Licence manager rebuild', 'In Progress', md5('demo-user-tech-lead')::uuid,             md5('demo-user-cjt-lead')::uuid,              true,  '',                             45),
    (5,  7, 'Microsoft 365 setup',     'Completed',   '11111111-1111-1111-1111-111111111101'::uuid, '11111111-1111-1111-1111-111111111105'::uuid, true,  '',                             60),
    (6,  8, 'Platform extension',      'In Progress', md5('demo-user-tech-lead')::uuid,             '11111111-1111-1111-1111-111111111105'::uuid, false, 'version 2 to be signed',       50),
    (7, 10, 'Azure implementation',    'In Progress', md5('demo-user-leaver')::uuid,                md5('demo-user-cjt-lead')::uuid,              true,  '',                             40)
) AS v(k, n, label, status, consultant, cjt, locked, waiting_on, age)
JOIN demo_accounts d ON d.n = v.n;

-- The estimate is set from the tasks below
INSERT INTO samsync.consultancy_projects (id, account_id, consultant_user_id, cjt_user_id, project_name, status_code, work_type_code,
    is_chargeable, is_invoiced, revenue, gross_profit, order_ref, booked_at, waiting_on, sow_required, sow_locked_at, due_on, created_at, updated_at,
    created_by_user_id)
SELECT id, account_id, consultant, cjt, name, status, 'Implementation', true, k = 5, 2400 + k * 350, 900 + k * 120, 'ORD-DEMO-' || (4000 + k),
       CASE WHEN k > 1 THEN now() - (age || ' days')::interval END,
       waiting_on, true, CASE WHEN locked THEN now() - ((age - 8) || ' days')::interval END,
       CASE WHEN status <> 'Completed' THEN CURRENT_DATE + k * 9 END, now() - (age || ' days')::interval, now() - (age || ' days')::interval, consultant
FROM sow_p
ON CONFLICT (id) DO NOTHING;

-- What was agreed. ago: days since it happened
CREATE TEMP TABLE sow_l ON COMMIT DROP AS
SELECT * FROM (VALUES
    (2, 1, 'Agreed', 'Platform',  'Snow Atlas',            NULL::int,  8),
    (2, 1, 'Agreed', 'SSO',       'Entra ID',              NULL,       8),
    (2, 1, 'Agreed', 'Connector', 'Microsoft 365',         NULL,       8),
    (2, 1, 'Agreed', 'Devices',   '',                      2500,       8),
    (3, 1, 'Signed', '',          '',                      NULL,      24),
    (3, 1, 'Agreed', 'Platform',  'Snow Atlas',            NULL,      24),
    (3, 1, 'Agreed', 'SSO',       'Okta',                  NULL,      24),
    (3, 1, 'Agreed', 'Connector', 'Entra ID',              NULL,      24),
    (3, 1, 'Agreed', 'Connector', 'Intune',                NULL,      24),
    (4, 1, 'Signed', '',          '',                      NULL,      36),
    (4, 1, 'Agreed', 'Platform',  'Snow License Manager',  NULL,      36),
    (4, 1, 'Agreed', 'SSO',       'Entra ID',              NULL,      36),
    (4, 1, 'Agreed', 'Connector', 'Active Directory',      NULL,      36),
    (4, 1, 'Agreed', 'Connector', 'vSphere or Hyper-V',    NULL,      36),
    (5, 1, 'Signed', '',          '',                      NULL,      52),
    (5, 1, 'Agreed', 'Platform',  'Snow Atlas',            NULL,      52),
    (5, 1, 'Agreed', 'Connector', 'Microsoft 365',         NULL,      52),
    (5, 1, 'Signed off', '',      '',                      NULL,       6),
    (6, 1, 'Signed', '',          '',                      NULL,      42),
    (6, 1, 'Agreed', 'Platform',  'Snow Atlas',            NULL,      42),
    (6, 1, 'Agreed', 'Connector', 'Entra ID',              NULL,      42),
    (6, 2, 'Agreed', 'Platform',  'Snow Atlas',            NULL,       4),
    (6, 2, 'Agreed', 'Connector', 'Entra ID',              NULL,       4),
    (6, 2, 'Added',  'Connector', 'Adobe Creative Cloud',  NULL,       4),
    (7, 1, 'Signed', '',          '',                      NULL,      33),
    (7, 1, 'Agreed', 'Platform',  'Snow Atlas',            NULL,      33),
    (7, 1, 'Agreed', 'SSO',       'Entra ID',              NULL,      33),
    (7, 1, 'Agreed', 'Connector', 'Azure',                 NULL,      33)
) AS v(k, version, kind, item_type, item, quantity, ago);

INSERT INTO samsync.sow_lines (id, project_id, version, kind, item_type, item, quantity, happened_on, agreed_by_contact_id, recorded_by_user_id)
SELECT md5('demo-sow-line-' || l.k || '-' || l.version || '-' || l.kind || '-' || l.item_type || '-' || l.item)::uuid, p.id, l.version, l.kind,
       l.item_type, l.item, l.quantity, CURRENT_DATE - l.ago,
       CASE WHEN l.kind IN ('Signed', 'Added', 'Signed off') THEN p.contact_id END, p.consultant
FROM sow_l l JOIN sow_p p USING (k)
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.audit_log (id, actor_user_id, source_app, action, entity_schema, entity_table, entity_id, diff_json, occurred_at)
SELECT md5('demo-sow-audit-' || s.id)::uuid, s.recorded_by_user_id, 'samsync', 'SowLineAdded', 'samsync', 'sow_lines', s.id,
       jsonb_build_object('actorEmail', u.email, 'data', jsonb_build_object('projectId', s.project_id, 'version', s.version, 'kind', s.kind,
           'itemType', s.item_type, 'item', s.item, 'quantity', s.quantity, 'happenedOn', s.happened_on)),
       s.happened_on + time '10:00'
FROM samsync.sow_lines s JOIN sow_p p ON p.id = s.project_id JOIN shared.users u ON u.id = s.recorded_by_user_id
ON CONFLICT (id) DO NOTHING;

-- Where each task has got to; a task not listed is New and not booked. booked: days from today
CREATE TEMP TABLE sow_s ON COMMIT DROP AS
SELECT * FROM (VALUES
    (1, 'sow',                            'In Progress', NULL::numeric, NULL::int),
    (2, 'sow',                            'Completed',   2,    NULL),
    (3, 'sow',                            'Completed',   2,    NULL),
    (3, 'platform:snow atlas',            'Completed',   3.5,  -12),
    (3, 'sso:okta',                       'Completed',   1,    -8),
    (3, 'connector:entra id',             'In Progress', NULL, 0),
    (3, 'connector:intune',               'New',         NULL, 5),
    (3, 'test:platform:snow atlas',       'New',         NULL, 12),
    (4, 'sow',                            'Completed',   2,    NULL),
    (4, 'platform:snow license manager',  'Completed',   6,    -20),
    (4, 'sso:entra id',                   'Completed',   1.5,  -13),
    (4, 'connector:active directory',     'In Progress', NULL, -1),
    (4, 'connector:vsphere or hyper-v',   'New',         NULL, 6),
    (5, 'sow',                            'Completed',   2,    NULL),
    (5, 'platform:snow atlas',            'Completed',   3.5,  -40),
    (5, 'connector:microsoft 365',        'Completed',   1,    -30),
    (5, 'test:platform:snow atlas',       'Completed',   0.5,  -15),
    (5, 'test:connector:microsoft 365',   'Completed',   0.5,  -14),
    (5, 'build',                          'Completed',   1.5,  -9),
    (6, 'sow',                            'Completed',   2,    NULL),
    (6, 'platform:snow atlas',            'Completed',   4,    -25),
    (6, 'connector:entra id',             'In Progress', NULL, -6),
    (7, 'sow',                            'Completed',   2,    NULL),
    (7, 'platform:snow atlas',            'Completed',   4,    -18),
    (7, 'sso:entra id',                   'New',         NULL, 3),
    (7, 'connector:azure',                'New',         NULL, 10)
) AS v(k, key, status, actual, booked);

-- The tasks SowRules.Tasks makes: each named item has a "Set up" and a "Test" task, between the SOW task and the build sheet
WITH items AS (
    SELECT k, item_type, item, min(version) AS version FROM sow_l WHERE item_type IN ('Platform', 'SSO', 'Connector') GROUP BY k, item_type, item
), made AS (
    SELECT k, item_type, item, version, false AS test FROM items
    UNION ALL
    SELECT k, item_type, item, version, true FROM items
), wanted AS (
    SELECT k, version,
           lower(CASE WHEN test AND item_type = 'SSO' THEN 'test:sso'
                      ELSE CASE WHEN test THEN 'test:' ELSE '' END || item_type || ':' || item END) AS key,
           CASE WHEN test THEN CASE item_type WHEN 'Platform' THEN 'Test ' || item WHEN 'SSO' THEN 'Test user access after single sign-on'
                                              ELSE 'Test ' || item || ' connector' END
                ELSE CASE item_type WHEN 'Platform' THEN 'Set up ' || item WHEN 'SSO' THEN 'Set up single sign-on and user access (' || item || ')'
                                    ELSE 'Set up ' || item || ' connector' END END AS name,
           CASE WHEN test THEN 0.5 WHEN item_type = 'Platform' THEN 4 ELSE 1 END AS hours,
           CASE WHEN test THEN 90000 WHEN item_type = 'Platform' THEN 30000 WHEN item_type = 'SSO' THEN 40000 ELSE 60000 END AS grp,
           array_position(ARRAY['Platform', 'SSO', 'Connector'], item_type) AS type_order, lower(item) COLLATE "C" AS item_order
    FROM made
    UNION ALL
    SELECT k, 1, 'sow', 'Create the statement of work', 2, 10000, 0, '' FROM sow_p
    UNION ALL
    SELECT DISTINCT k, 1, 'build', 'Create the build sheet', 2, 100000, 0, '' FROM sow_l
), ordered AS (
    SELECT w.*, w.grp + 10 * (row_number() OVER (PARTITION BY k, grp ORDER BY type_order, item_order) - 1) AS sort_order FROM wanted w
)
INSERT INTO samsync.consultancy_tasks (id, project_id, assigned_user_id, task_name, status_code, estimated_hours, actual_hours, booked_at,
    sort_order, sow_key, sow_version, sow_out_of_date, created_at, updated_at, created_by_user_id)
SELECT md5('demo-sow-task-' || w.k || '-' || w.key)::uuid, p.id, p.consultant, w.name, coalesce(s.status, 'New'), w.hours, s.actual,
       (CURRENT_DATE + s.booked)::timestamp AT TIME ZONE 'Europe/London', w.sort_order, w.key, w.version,
       -- a newer version flags what isn't done
       w.key <> 'sow' AND coalesce(s.status, 'New') <> 'Completed' AND w.version < (SELECT coalesce(max(l.version), 1) FROM sow_l l WHERE l.k = w.k),
       now() - (p.age || ' days')::interval, now() - (p.age || ' days')::interval, p.consultant
FROM ordered w
JOIN sow_p p USING (k)
LEFT JOIN sow_s s ON s.k = w.k AND s.key = w.key
-- a draft has only its SOW task
WHERE w.key = 'sow' OR EXISTS (SELECT 1 FROM sow_l l WHERE l.k = w.k)
ON CONFLICT DO NOTHING;

UPDATE samsync.consultancy_projects c
SET estimated_hours = (SELECT coalesce(sum(t.estimated_hours), 0) FROM samsync.consultancy_tasks t WHERE t.project_id = c.id AND t.archived_at IS NULL)
FROM sow_p p WHERE c.id = p.id AND c.estimated_hours = 0;

-- The SOW document of each. The template is there once the admin console has started; until then the format picks it
INSERT INTO samsync.documents (id, account_id, project_id, consultant_user_id, document_name, document_date, document_format, template_id,
    assessment_metrics_json, created_by_user_id)
SELECT md5('demo-sow-doc-' || p.k)::uuid, p.account_id, p.id, p.consultant, p.name || ' SOW', CURRENT_DATE - p.age, 'Statement of Work',
       (SELECT t.id FROM shared.document_templates t WHERE t.template_key = 'statement-of-work'),
       jsonb_build_object('answers', jsonb_strip_nulls(jsonb_build_object(
           'products', coalesce((SELECT jsonb_agg(DISTINCT l.item) FROM sow_l l WHERE l.k = p.k AND l.item_type = 'Platform'), '["Snow Atlas"]'),
           'connectors', (SELECT jsonb_agg(DISTINCT l.item) FROM sow_l l WHERE l.k = p.k AND l.item_type = 'Connector'),
           'sso_provider', (SELECT min(l.item) FROM sow_l l WHERE l.k = p.k AND l.item_type = 'SSO'),
           'overview_text', 'Made-up demo statement of work.'))),
       p.consultant
FROM sow_p p
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ a little for the other pages
CREATE TEMP TABLE demo_staff ON COMMIT DROP AS
SELECT * FROM (VALUES
    ('jordan', '11111111-1111-1111-1111-111111111103'::uuid),
    ('samira', '11111111-1111-1111-1111-111111111102'::uuid),
    ('taylor', '11111111-1111-1111-1111-111111111105'::uuid),
    ('rowan',  md5('demo-user-tech-lead')::uuid),
    ('noor',   md5('demo-user-cjt-lead')::uuid)
) AS v(who, id);

INSERT INTO samsync.problems (id, title, description, status, owner_user_id, product, root_cause, workaround, created_at, resolved_at, created_by_user_id)
SELECT md5('demo-problem-' || v.n)::uuid, v.title, v.description, v.status, s.id, v.product, v.root_cause, v.workaround,
       now() - (v.ago || ' days')::interval, CASE WHEN v.status = 'Resolved' THEN now() - interval '3 days' END, s.id
FROM (VALUES
    (1, 'Agents stop reporting after an upgrade', 'Several customers see devices drop off after the latest agent upgrade.', 'Investigating', 'rowan',
        'Snow License Manager Core', '', 'Restart the agent service.', 12),
    (2, 'Connector sync fails overnight', 'The nightly connector run times out.', 'Known error', 'jordan',
        'ServiceNow Connector', 'The token expires during long runs.', 'Run the sync again in the morning.', 25),
    (3, 'Duplicate rows in licence position reports', 'Reports list some applications twice.', 'Suspected', 'samira',
        'Snow License Manager Core', '', '', 4),
    (4, 'SaaS usage data a day late', 'Usage figures arrived a day behind.', 'Resolved', 'jordan',
        'SaaS Manager', 'A scheduled job ran before the data was ready.', '', 40)
) AS v(n, title, description, status, who, product, root_cause, workaround, ago)
JOIN demo_staff s USING (who)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.problem_cases (problem_id, case_id)
SELECT md5('demo-problem-' || v.problem)::uuid, c.id
FROM (VALUES (1, '1-1'), (1, '7-1'), (1, '13-2'), (2, '3-1'), (2, '9-2')) AS v(problem, ref)
JOIN shared.cases c ON c.id = md5('demo-case-' || v.ref)::uuid
ON CONFLICT DO NOTHING;

INSERT INTO shared.timeline_notes (id, entity_type, entity_id, author_user_id, body, created_at, updated_at)
SELECT md5('demo-note-' || v.n)::uuid, v.type, e.id, s.id, v.body, now() - (v.ago || ' days')::interval, now() - (v.ago || ' days')::interval
FROM (VALUES
    ( 1, 'Account', '1',  'noor',   'Kick-off booked. They want one point of contact for questions.',       6),
    ( 2, 'Account', '2',  'samira', 'Audit findings shared with their IT Director. Follow up next week.',   3),
    ( 3, 'Account', '3',  'taylor', 'Procurement asked for the renewal quote early this year.',            11),
    ( 4, 'Account', '5',  'rowan',  'Data centre move finishes this month; expect inventory gaps.',        18),
    ( 5, 'Account', '8',  'noor',   'Happy with the platform. Interested in SaaS metering.',                2),
    ( 6, 'Account', '12', 'taylor', 'New ITAM Manager started. Offer an introduction session.',             9),
    ( 7, 'Project', 'sow-2', 'noor',   'SOW sent for signature. Chased once by phone.',                     5),
    ( 8, 'Project', 'sow-3', 'jordan', 'Platform and single sign-on done. Connectors next.',                7),
    ( 9, 'Project', 'sow-4', 'rowan',  'Server rebuild took much longer than planned: old database.',      13),
    (10, 'Project', 'sow-5', 'taylor', 'Signed off. Invoice raised.',                                       6),
    (11, 'Project', 'sow-6', 'rowan',  'They added Adobe Creative Cloud. New SOW version needs signing.',   4),
    (12, 'Project', 'sow-7', 'noor',   'Consultant has left. Somebody else needs to pick this up.',         2),
    (13, 'Case',    '1-1',   'jordan', 'Reproduced on two devices. Logs collected.',                        1),
    (14, 'Case',    '3-1',   'jordan', 'Sync ran cleanly by hand. Watching tonight.',                       2),
    (15, 'Case',    '7-1',   'rowan',  'Linked to the agent upgrade problem.',                              1)
) AS v(n, type, ref, who, body, ago)
JOIN demo_staff s USING (who)
JOIN (SELECT 'Account' AS type, n::text AS ref, id FROM demo_accounts
      UNION ALL SELECT 'Project', 'sow-' || k, id FROM sow_p
      UNION ALL SELECT 'Case', d.n || '-1', md5('demo-case-' || d.n || '-1')::uuid FROM demo_accounts d) e USING (type, ref)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.calendar_events (id, account_id, title, event_type, scheduled_date, status, starts_at, duration_minutes, organiser_user_id, created_by_user_id)
SELECT md5('demo-event-' || v.n)::uuid, d.id, d.name || ': ' || v.title, v.type, CURRENT_DATE + v.days, v.status,
       (CURRENT_DATE + v.days + make_time(v.hour, 0, 0)) AT TIME ZONE 'Europe/London', 60, s.id, s.id
FROM (VALUES
    ( 1,  1, 'kick-off call',        'Kick-off',     -6, 10, 'Completed', 'noor'),
    ( 2,  3, 'renewal call',         'Call',         -2, 14, 'Completed', 'taylor'),
    ( 3,  4, 'connector session',    'Session',       0, 11, 'Confirmed', 'jordan'),
    ( 4,  5, 'rebuild working time', 'Consultancy',   1,  9, 'Confirmed', 'rowan'),
    ( 5,  8, 'SOW sign-off call',    'Sign-off',      2, 15, 'Planned',   'noor'),
    ( 6,  2, 'quarterly review',     'QBR',           4, 13, 'Planned',   'samira'),
    ( 7,  7, 'follow-up check-in',   'Check-in',      7, 10, 'Planned',   'taylor'),
    ( 8, 10, 'handover call',        'Call',          9, 16, 'Planned',   'noor'),
    ( 9, 12, 'healthcheck',          'Healthcheck',  13,  9, 'Planned',   'jordan'),
    (10,  6, 'renewal reminder',     'Reminder',     18,  9, 'Planned',   'taylor')
) AS v(n, account, title, type, days, hour, status, who)
JOIN demo_accounts d ON d.n = v.account
JOIN demo_staff s USING (who)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.contract_hours (account_id, hours_per_period, period_months, period_start)
SELECT d.id, v.hours, 3, CURRENT_DATE - 45
FROM (VALUES (1, 40), (4, 24), (8, 16)) AS v(account, hours)
JOIN demo_accounts d ON d.n = v.account
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO samsync.time_entries (id, account_id, user_id, entry_date, hours, note)
SELECT md5('demo-time-' || v.n)::uuid, d.id, s.id, CURRENT_DATE - v.ago, v.hours, v.note
FROM (VALUES
    (1, 1, 'jordan', 30, 7.5, 'Platform setup'),
    (2, 1, 'rowan',  16, 4,   'Connector troubleshooting'),
    (3, 1, 'noor',    5, 1.5, 'Planning call'),
    (4, 4, 'jordan', 12, 3.5, 'Atlas configuration'),
    (5, 4, 'jordan',  8, 1,   'Single sign-on'),
    (6, 8, 'rowan',  25, 4,   'Platform setup'),
    (7, 8, 'rowan',   6, 7.5, 'Extension scoping')
) AS v(n, account, who, ago, hours, note)
JOIN demo_accounts d ON d.n = v.account
JOIN demo_staff s USING (who)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.account_plans (account_id, qbr_cadence_months, qbr_cadence_set_on, qbr_owner_user_id)
SELECT d.id, 3, CURRENT_DATE - 70, s.id
FROM (VALUES (1, 'noor'), (2, 'samira'), (8, 'taylor')) AS v(account, who)
JOIN demo_accounts d ON d.n = v.account
JOIN demo_staff s USING (who)
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO samsync.account_plan_items (id, account_id, kind, title, notes, owner_user_id, review_date)
SELECT md5('demo-plan-' || v.account || '-' || v.kind)::uuid, d.id, v.kind, v.title, '', s.id, CURRENT_DATE + v.days
FROM (VALUES
    (1, 'Goal',        'One licence position for every major vendor by year end', 'noor',   60),
    (1, 'Risk',        'Only one person knows the platform',                      'jordan', 20),
    (1, 'Opportunity', 'SaaS metering for the finance team',                      'taylor', 35),
    (2, 'Goal',        'Close the audit findings',                                'samira', 14),
    (2, 'Risk',        'Renewal at risk while findings are open',                 'samira', 10),
    (8, 'Objective',   'All servers reporting inventory',                         'rowan',  28),
    (8, 'Opportunity', 'Connect Adobe Creative Cloud',                            'taylor', 21)
) AS v(account, kind, title, who, days)
JOIN demo_accounts d ON d.n = v.account
JOIN demo_staff s USING (who)
ON CONFLICT (id) DO NOTHING;

COMMIT;
