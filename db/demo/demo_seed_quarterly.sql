-- =============================================================================
-- demo/demo_seed_quarterly.sql
-- Two years of history for the quarterly management report, on the DEMO database only (apply-db.ps1 -Demo, after
-- demo_seed_showcase.sql): long-standing and past customers, services added and dropped, finished projects, HOT spells,
-- contacts and survey answers. Same rules as the other demo seeds: made up only, ids from fixed text, ON CONFLICT DO NOTHING,
-- seeded rows updated only where still as seeded, dates relative to the day it runs. It adds no cases, and leaves the six
-- showcase stories alone (bar the next contract Contoso Pharma's "Renewed" one needs).
-- =============================================================================

BEGIN;

DO $$
BEGIN
    IF current_database() NOT LIKE '%demo%' THEN
        RAISE EXCEPTION 'demo_seed_quarterly.sql only runs against a demo database, not %', current_database();
    END IF;
END $$;

-- demo.today is only set by tests, to load "as if" on another day
CREATE OR REPLACE FUNCTION pg_temp.today() RETURNS date LANGUAGE sql STABLE AS
$$ SELECT coalesce(nullif(current_setting('demo.today', true), '')::date, (now() AT TIME ZONE 'Europe/London')::date) $$;

-- The first day of the Softcat quarter `k` before this one (they start in August, November, February and May)
CREATE OR REPLACE FUNCTION pg_temp.q(k int) RETURNS date LANGUAGE sql STABLE AS
$$ SELECT (date_trunc('month', pg_temp.today()) - (((extract(month FROM pg_temp.today())::int + 4) % 3) + 3 * k) * interval '1 month')::date $$;

-- Day `d` of that quarter: never today or later, and never a weekend or holiday (those move back)
CREATE OR REPLACE FUNCTION pg_temp.qday(k int, d int) RETURNS date LANGUAGE plpgsql STABLE AS
$$
DECLARE x date := least(pg_temp.q(k) + d, pg_temp.today() - 1);
BEGIN
    WHILE extract(isodow FROM x) > 5 OR to_char(x, 'MM-DD') IN ('12-25', '12-26', '12-28', '01-01') LOOP x := x - 1; END LOOP;
    RETURN x;
END
$$;

CREATE OR REPLACE FUNCTION pg_temp.at_hour(d date, h int) RETURNS timestamptz LANGUAGE sql IMMUTABLE AS
$$ SELECT (d + make_time(h, 0, 0)) AT TIME ZONE 'Europe/London' $$;

CREATE TEMP TABLE qst ON COMMIT DROP AS
SELECT v.who, u.id FROM (VALUES
    ('alex', '11111111-1111-1111-1111-111111111101'::uuid), ('samira', '11111111-1111-1111-1111-111111111102'::uuid),
    ('jordan', '11111111-1111-1111-1111-111111111103'::uuid), ('casey', '11111111-1111-1111-1111-111111111104'::uuid),
    ('taylor', '11111111-1111-1111-1111-111111111105'::uuid), ('rowan', md5('demo-user-tech-lead')::uuid), ('noor', md5('demo-user-cjt-lead')::uuid)
) v(who, id) JOIN shared.users u ON u.id = v.id;

CREATE TEMP TABLE qa ON COMMIT DROP AS
SELECT n, a.id, a.name FROM generate_series(1, 19) n JOIN shared.accounts a ON a.id = ('0bb17000-0000-4000-8000-' || lpad(n::text, 12, '0'))::uuid;

-- ------------------------------------------------------------ long-standing customers
-- demo_seed.sql gives everyone a one year contract, which would make them all new: most have been with us for years
UPDATE shared.account_renewals r SET start_date = r.end_date - (1095 + (a.n % 3) * 365), deal_length = (3 + a.n % 3) || ' Year'
FROM qa a WHERE r.id = md5('demo-renewal-' || a.n)::uuid AND a.n NOT IN (9, 11, 13, 15, 17) AND r.end_date - r.start_date = 365;
-- and a few joined during the two years
UPDATE shared.account_renewals r SET start_date = pg_temp.qday(j.k, j.d)
FROM (VALUES (9, 6, 25), (11, 5, 20), (13, 7, 30), (15, 3, 20), (17, 1, 25)) j(n, k, d)
WHERE r.id = md5('demo-renewal-' || j.n)::uuid AND r.end_date - r.start_date = 365 AND pg_temp.qday(j.k, j.d) < r.end_date - 365;

-- Contoso Pharma renewed: the contract that follows
INSERT INTO shared.account_renewals (id, account_id, billing_schedule, deal_length, start_date, end_date, license_count, note, renewal_value, service_id)
SELECT md5('demo-quarterly-next-1')::uuid, r.account_id, r.billing_schedule, '3 Year', r.end_date + 1, r.end_date + 1096, r.license_count, 'Renewed for three years', 42500, r.service_id
FROM shared.account_renewals r WHERE r.id = md5('demo-renewal-1')::uuid
ON CONFLICT (id) DO NOTHING;
INSERT INTO shared.renewal_products (renewal_id, account_product_id)
SELECT md5('demo-quarterly-next-1')::uuid, md5('demo-ap-1')::uuid
FROM shared.account_renewals r WHERE r.id = md5('demo-quarterly-next-1')::uuid
ON CONFLICT DO NOTHING;

-- Contract values, bar a few nobody has entered
UPDATE shared.account_renewals r SET renewal_value = 9000 + a.n * 2400
FROM qa a WHERE r.id = md5('demo-renewal-' || a.n)::uuid AND r.renewal_value IS NULL AND a.n NOT IN (3, 12, 17);

-- Each second product sits on the customer's contract, so when it was added is known
INSERT INTO shared.renewal_products (renewal_id, account_product_id)
SELECT r.id, p.id FROM qa a
JOIN shared.account_renewals r ON r.id = md5('demo-renewal-' || a.n)::uuid
JOIN shared.account_products p ON p.id = md5('demo-ap2-' || a.n)::uuid
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ customers who have left, and one more who has just joined
-- k, d: the quarter and day their contract ended. k = -1: the new one
CREATE TEMP TABLE ql ON COMMIT DROP AS
SELECT v.*, md5('demo-quarterly-account-' || v.i)::uuid AS id FROM (VALUES
    (1, 'Fourth Coffee Roasters',   0, 10, 'Moved to a competitor after a price review', 18500),
    (2, 'Trey Research',            0, 38, 'Merged with their parent company, which does this itself', 26000),
    (3, 'Humongous Insurance',      1, 30, 'Budget cut: stopped the service', 31000),
    (4, 'City Power and Light',     2, 50, 'Moved to a competitor', 22000),
    (5, 'Graphic Design Institute', 3, 45, 'Closed the team that looked after licensing', 9500),
    (6, 'The Phone Company',        4, 60, 'Unhappy with how long fixes took', 41000),
    (7, 'Adventure Works Cycles',   6, 40, 'Took software asset management in house', 14000),
    (8, 'Relecloud Media',         -1, 18, NULL, 24000)
) v(i, name, k, d, reason, value);

INSERT INTO shared.accounts (id, name, softcat_acct_code, account_manager, is_active)
SELECT id, name, 'DEMO-PAST-' || lpad(i::text, 2, '0'), (ARRAY['Priya Shah', 'Jamie Ellis', 'Morgan Price', 'Alisha Khan'])[1 + i % 4], true FROM ql
ON CONFLICT (id) DO NOTHING;
UPDATE shared.accounts a SET is_active = false, retired_at = pg_temp.at_hour(pg_temp.qday(l.k, l.d), 17), retired_reason = l.reason,
       retired_by_user_id = (SELECT id FROM qst WHERE who = 'noor')
FROM ql l WHERE a.id = l.id AND l.k >= 0 AND a.retired_at IS NULL;

INSERT INTO samsync.account_profiles (account_id, platform_lookup_id, customer_type, device_count, cjt_contact_user_id, sam_support_user_id)
SELECT id, '22222222-2222-2222-2222-222222222101'::uuid, 'Platform', 600 + i * 150,
       (SELECT id FROM qst WHERE who = CASE WHEN i % 2 = 0 THEN 'noor' ELSE 'taylor' END), (SELECT id FROM qst WHERE who = 'jordan')
FROM ql
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO shared.account_renewals (id, account_id, billing_schedule, deal_length, start_date, end_date, license_count, renewal_value)
SELECT md5('demo-quarterly-renewal-' || i)::uuid, id, 'Annual', '3 Year',
       CASE WHEN k < 0 THEN pg_temp.qday(0, d) ELSE pg_temp.q(9) + i * 17 END,
       CASE WHEN k < 0 THEN pg_temp.qday(0, d) + 1095 ELSE pg_temp.qday(k, d) END,
       600 + i * 150, value
FROM ql
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.account_products (id, account_id, product_id)
SELECT md5('demo-quarterly-ap-' || l.i || '-' || p.product_name)::uuid, l.id, p.id
FROM ql l JOIN shared.products p ON p.product_name = 'Snow License Manager Core' OR (l.i % 2 = 0 AND p.product_name = 'SaaS Manager')
ON CONFLICT (id) DO NOTHING;
INSERT INTO shared.renewal_products (renewal_id, account_product_id)
SELECT md5('demo-quarterly-renewal-' || l.i)::uuid, ap.id FROM ql l JOIN shared.account_products ap ON ap.account_id = l.id
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ services added by existing customers (their own add-on contract)
CREATE TEMP TABLE qx ON COMMIT DROP AS
SELECT v.n, v.product, v.k, v.d, a.id AS account_id, p.id AS product_id, md5('demo-quarterly-addon-' || v.n || '-' || v.product)::uuid AS id
FROM (VALUES
    (7, 'SaaS Manager', 0, 12), (10, 'SaaS Manager', 0, 25), (14, 'Oracle Management Option', 0, 40),
    (9, 'SaaS Manager', 1, 20), (12, 'Oracle Management Option', 2, 30), (18, 'ServiceNow Connector', 3, 14),
    (11, 'Oracle Management Option', 4, 40), (8, 'SaaS Manager', 5, 20), (13, 'Oracle Management Option', 6, 35)
) v(n, product, k, d)
JOIN qa a ON a.n = v.n JOIN shared.products p ON p.product_name = v.product;

INSERT INTO shared.account_products (id, account_id, product_id)
SELECT id, account_id, product_id FROM qx
ON CONFLICT (id) DO NOTHING;
INSERT INTO shared.account_renewals (id, account_id, billing_schedule, deal_length, start_date, end_date, license_count, note, renewal_value, owner_user_id, service_id)
SELECT x.id, x.account_id, 'Annual', 'Add-on', pg_temp.qday(x.k, x.d), r.end_date, 0, 'Add-on: ' || x.product, 1500 + x.n * 200,
       (SELECT id FROM qst WHERE who = 'taylor'), r.service_id
FROM qx x JOIN shared.account_renewals r ON r.id = md5('demo-renewal-' || x.n)::uuid
WHERE r.end_date > pg_temp.qday(x.k, x.d)
ON CONFLICT (id) DO NOTHING;
INSERT INTO shared.renewal_products (renewal_id, account_product_id)
SELECT x.id, x.id FROM qx x JOIN shared.account_renewals r ON r.id = x.id
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ and services dropped
UPDATE shared.account_products p SET ended_at = pg_temp.at_hour(pg_temp.qday(v.k, v.d), 12)
FROM (VALUES (8, 0, 30), (14, 2, 45), (16, 5, 50)) v(n, k, d)
WHERE p.id = md5('demo-ap2-' || v.n)::uuid AND p.ended_at IS NULL;

-- ------------------------------------------------------------ past projects
-- k: quarters back. d: the day it started. len: days it ran; 0 = still open. x: hours taken against planned. inv: invoiced
-- Finished quarters get each one twice, the second for another customer three days later: a busy team, not a sudden rush now
CREATE TEMP TABLE qp ON COMMIT DROP AS
SELECT v.i + 100 * c.c AS i, v.k, a.n, v.work, v.label, v.chargeable, v.hours, v.d + 3 * c.c AS d, v.len, v.x, v.inv, md5('demo-quarterly-project-' || (v.i + 100 * c.c))::uuid AS id, a.id AS account_id, a.name || ' ' || v.label AS project_name,
       (SELECT id FROM qst WHERE who = (ARRAY['jordan', 'rowan', 'alex'])[1 + v.i % 3]) AS consultant,
       (SELECT id FROM qst WHERE who = CASE WHEN v.i % 2 = 0 THEN 'noor' ELSE 'taylor' END) AS cjt
FROM (VALUES
    ( 1, 7,  7, 'Healthcheck', 'licence healthcheck',     true,  24,  8, 20, 0.9, true), ( 2, 7,  8, 'Upgrade',    'platform upgrade',       true,  32, 20, 30, 1.0, true),
    ( 3, 7, 10, 'Scoping',     'SaaS scoping',            false,  8, 35, 10, 1.0, false),( 4, 7, 12, 'Buildsheet', 'server build',           true,  40, 40, 35, 0.9, true),
    ( 5, 6,  8, 'Healthcheck', 'annual healthcheck',      true,  24,  5, 25, 1.0, true), ( 6, 6, 14, 'Upgrade',    'agent upgrade',          true,  30, 18, 30, 1.1, true),
    ( 7, 6, 10, 'Scoping',     'connector scoping',       false,  9, 30, 12, 1.0, false),( 8, 6, 16, 'Buildsheet', 'reporting build',        true,  36, 45, 30, 0.9, true),
    ( 9, 5,  7, 'Healthcheck', 'Oracle position review',  true,  28,  6, 24, 0.9, true), (10, 5, 12, 'Upgrade',    'platform upgrade',       true,  32, 22, 28, 1.0, true),
    (11, 5, 18, 'Scoping',     'move to cloud scoping',   false, 10, 36, 14, 1.0, false),(12, 5, 10, 'Buildsheet', 'connector build',        true,  30, 44, 30, 1.0, true),
    (13, 4, 14, 'Healthcheck', 'licence healthcheck',     true,  24,  9, 20, 1.0, true), (14, 4,  8, 'Buildsheet', 'SaaS Manager build',     true,  44, 15, 40, 1.1, true),
    (15, 4, 11, 'Scoping',     'audit readiness chat',    false,  9, 33, 10, 0.9, false),(16, 4, 16, 'Upgrade',    'agent upgrade',          true,  28, 40, 30, 0.9, true),
    (17, 3,  7, 'Healthcheck', 'annual healthcheck',      true,  26,  7, 22, 0.9, true), (18, 3, 13, 'Upgrade',    'platform upgrade',       true,  34, 20, 35, 1.0, true),
    (19, 3, 12, 'Scoping',     'reporting workshop',      false, 10, 38, 12, 1.0, false),(20, 3, 15, 'Buildsheet', 'onboarding build',       true,  48, 30, 45, 1.0, true),
    (21, 2,  9, 'Healthcheck', 'licence healthcheck',     true,  24,  6, 25, 1.0, true), (22, 2, 14, 'Buildsheet', 'connector build',        true,  36, 18, 35, 0.9, true),
    (23, 2,  8, 'Scoping',     'extra reporting help',    false, 12, 34, 15, 1.0, false),(24, 2, 18, 'Upgrade',    'platform upgrade',       true,  40, 40, 35, 1.1, true),
    (25, 1,  7, 'Healthcheck', 'annual healthcheck',      true,  28,  5, 22, 0.9, true), (26, 1, 10, 'Upgrade',    'agent upgrade',          true,  32, 12, 30, 1.0, true),
    (27, 1, 16, 'Buildsheet',  'reporting build',         true,  40, 25, 35, 1.0, false),(28, 1, 11, 'Scoping',    'data tidy-up help',      false, 12, 30, 20, 1.0, false),
    (29, 1, 15, 'Healthcheck', 'post onboarding check',   true,  16, 50, 20, 0.9, true), (30, 0,  9, 'Healthcheck','Oracle position review', true,  20,  6, 18, 1.0, false),
    (31, 0, 12, 'Scoping',     'recovery support',        false, 24,  8, 30, 1.1, false),(32, 0,  8, 'Upgrade',    'upgrade put right',      false, 20, 14, 25, 1.2, false),
    (33, 0, 14, 'Healthcheck', 'goodwill healthcheck',    false, 16, 25, 20, 1.0, false),(34, 0, 17, 'Buildsheet', 'connector build',        true,  32, 30,  0, 0.5, false)
) v(i, k, n, work, label, chargeable, hours, d, len, x, inv)
JOIN generate_series(0, 1) c(c) ON c.c = 0 OR v.k > 0
JOIN qa a ON a.n = CASE WHEN c.c = 0 THEN v.n ELSE 7 + (v.n - 2) % 12 END;

-- The trigger would stamp every finished one as finished now
ALTER TABLE samsync.consultancy_projects DISABLE TRIGGER consultancy_projects_completed_at;
INSERT INTO samsync.consultancy_projects (id, account_id, consultant_user_id, cjt_user_id, project_name, status_code, work_type_code, estimated_hours,
    is_chargeable, is_invoiced, revenue, gross_profit, booked_at, due_on, completed_at, created_at, updated_at)
SELECT p.id, p.account_id, p.consultant, p.cjt, p.project_name, CASE WHEN p.len = 0 THEN 'In Progress' ELSE 'Completed' END, p.work, p.hours,
       p.chargeable, p.inv, CASE WHEN p.chargeable THEN p.hours * 110 ELSE 0 END, CASE WHEN p.chargeable THEN p.hours * 45 ELSE 0 END,
       pg_temp.qday(p.k, p.d)::timestamp AT TIME ZONE 'UTC',
       -- one in six ran past its date
       CASE WHEN p.len = 0 THEN pg_temp.today() + 20 ELSE pg_temp.qday(p.k, p.d + p.len) + CASE WHEN p.i % 6 = 0 THEN -5 ELSE 7 END END,
       CASE WHEN p.len > 0 THEN pg_temp.at_hour(pg_temp.qday(p.k, p.d + p.len), 16) END,
       pg_temp.at_hour(pg_temp.qday(p.k, p.d), 9), pg_temp.at_hour(pg_temp.qday(p.k, p.d + p.len), 16)
FROM qp p
ON CONFLICT (id) DO NOTHING;
ALTER TABLE samsync.consultancy_projects ENABLE TRIGGER consultancy_projects_completed_at;

INSERT INTO samsync.consultancy_tasks (id, project_id, assigned_user_id, task_name, status_code, estimated_hours, actual_hours, booked_at, sort_order, created_at, updated_at)
SELECT md5('demo-quarterly-task-' || p.i || '-' || t.k)::uuid, p.id, p.consultant, t.name,
       CASE WHEN p.len > 0 OR t.k = 1 THEN 'Completed' ELSE 'In Progress' END, p.hours / 2.0,
       CASE WHEN p.len > 0 OR t.k = 1 THEN round(p.hours / 2.0 * p.x, 1) END,
       pg_temp.at_hour(pg_temp.qday(p.k, p.d + (t.k - 1) * greatest(p.len / 2, 5)), 9), t.k * 10,
       pg_temp.at_hour(pg_temp.qday(p.k, p.d), 9), pg_temp.at_hour(pg_temp.qday(p.k, p.d), 9)
FROM qp p CROSS JOIN (VALUES (1, 'Do the work'), (2, 'Write it up and hand over')) t(k, name)
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ HOT spells further back, and before two of the leavers went
INSERT INTO samsync.hot_customer_periods (id, account_id, started_at, ended_at, level_at_start, started_by_user_id, ended_by_user_id, reason, resolution)
SELECT md5('demo-quarterly-hot-' || v.i)::uuid, v.account_id, pg_temp.at_hour(pg_temp.qday(v.k, v.d), 10), pg_temp.at_hour(pg_temp.qday(v.k, v.d + v.len), 15),
       v.level, (SELECT id FROM qst WHERE who = 'rowan'), (SELECT id FROM qst WHERE who = 'alex'), v.reason, v.resolution
FROM (
    SELECT 1 AS i, id AS account_id, 1 AS k, 60 AS d, 25 AS len, 'Red' AS level, 'Price increase questioned at director level' AS reason, 'Terms explained; they gave notice later' AS resolution FROM ql WHERE i = 1
    UNION ALL SELECT 2, id, 3, 70, 40, 'Red', 'Fixes taking weeks', 'Weekly calls set up; they still left' FROM ql WHERE i = 6
    UNION ALL SELECT 3, id, 5, 30, 21, 'Amber', 'Upload failures for a fortnight', 'Network change on their side' FROM qa WHERE n = 8
    UNION ALL SELECT 4, id, 6, 15, 32, 'Amber', 'Report figures disputed', 'Figures rebuilt and agreed' FROM qa WHERE n = 10
    UNION ALL SELECT 5, id, 7, 50, 18, 'Green', 'New manager wanted a review', 'Review held' FROM qa WHERE n = 7
) v
ON CONFLICT DO NOTHING;

-- ------------------------------------------------------------ who we spoke to in earlier quarters (not the stories' customers)
INSERT INTO samsync.account_activities (id, account_id, activity_type, activity_date, summary, created_by_user_id, created_at)
SELECT md5('demo-quarterly-activity-' || a.n || '-' || k)::uuid, a.id, t.type, pg_temp.qday(k, 12 + (a.n * 3) % 40),
       CASE t.type WHEN 'QBR' THEN 'Quarterly review.' ELSE 'Catch-up call.' END, (SELECT id FROM qst WHERE who = 'taylor'),
       pg_temp.at_hour(pg_temp.qday(k, 12 + (a.n * 3) % 40), 16)
FROM qa a CROSS JOIN generate_series(1, 7) k
CROSS JOIN LATERAL (SELECT CASE WHEN (a.n + k) % 3 = 0 THEN 'Call' ELSE 'QBR' END AS type) t
WHERE a.n BETWEEN 7 AND 18 AND (a.n + k) % 7 <> 0
ON CONFLICT (id) DO NOTHING;

-- ------------------------------------------------------------ survey answers further back
INSERT INTO shared.contact_survey_responses (id, account_id, contact_id, survey_type, score, responded_on, source, created_by_user_id)
SELECT md5('demo-quarterly-survey-' || a.n || '-' || k || '-' || t.type)::uuid, a.id, c.id, t.type,
       CASE t.type WHEN 'NPS' THEN least(10, 6 + (a.n + k) % 5) ELSE least(5, 3 + (a.n + k) % 3) END,
       pg_temp.qday(k, 30 + a.n), 'Manual', (SELECT id FROM qst WHERE who = 'taylor')
FROM qa a CROSS JOIN generate_series(1, 7) k CROSS JOIN (VALUES ('NPS'), ('CSAT')) t(type)
JOIN LATERAL (SELECT id FROM shared.contacts c WHERE c.account_id = a.id ORDER BY md5(c.id::text || k) LIMIT 1) c ON true
WHERE a.n IN (8, 10, 12, 14, 16, 18)
ON CONFLICT (id) DO NOTHING;

COMMIT;
