-- =============================================================================
-- demo/demo_seed.sql
-- Issue #140: made-up customers, renewals, products, contacts, cases, projects and HOT history for the DEMO
-- database only (apply-db.ps1 -Demo, after 003 and 007). Every name is fictional; emails use .example domains.
-- Builds on 007's 18 sample customers (ids 0bb17000-...) and 003's sample staff (ids 11111111-...).
-- Idempotent: ids are derived from fixed text, ON CONFLICT DO NOTHING. Dates are relative to the day it runs.
-- The guard below stops it running against anything but a demo database.
-- =============================================================================

-- Inside the transaction, so a failed guard rolls everything back even when the runner keeps going after errors.
BEGIN;

DO $$
BEGIN
    IF current_database() NOT LIKE '%demo%' THEN
        RAISE EXCEPTION 'demo_seed.sql only runs against a demo database, not %', current_database();
    END IF;
END $$;

-- Products
INSERT INTO shared.products (id, product_name, product_set, product_vendor, is_connector)
VALUES
    (md5('demo-product-1')::uuid, 'Snow License Manager Core', 'Platform',  'Flexera / Snow', false),
    (md5('demo-product-2')::uuid, 'SaaS Manager',              'Platform',  'Flexera / Snow', false),
    (md5('demo-product-3')::uuid, 'Oracle Management Option',  'Option',    'Flexera / Snow', false),
    (md5('demo-product-4')::uuid, 'ServiceNow Connector',      'Connector', 'Flexera / Snow', true),
    (md5('product-sam-intelligence')::uuid, 'SAM Intelligence', 'Snow',     'Softcat',        false)
ON CONFLICT (product_name) DO NOTHING;

-- One row per made-up customer, with a number n (1..18) to vary the data
CREATE TEMP TABLE demo_accounts ON COMMIT DROP AS
SELECT a.id, a.name, row_number() OVER (ORDER BY a.softcat_acct_code)::int AS n
FROM shared.accounts a
WHERE a.softcat_acct_code LIKE 'DEMO-ORBIT-%';

-- Account profiles: platform, managed service, HOT, devices, owners
INSERT INTO samsync.account_profiles (account_id, platform_lookup_id, platform_location_lookup_id, customer_type, is_managed_service,
    managed_service_type, is_hot_customer, hot_level_code, device_count, next_renewal_date, sam_support_user_id, intel_analyst_user_id)
SELECT d.id,
       CASE WHEN d.n <= 8 THEN '22222222-2222-2222-2222-222222222101'::uuid ELSE '22222222-2222-2222-2222-222222222102'::uuid END,
       CASE WHEN d.n <= 8 THEN '22222222-2222-2222-2222-222222222104'::uuid ELSE '22222222-2222-2222-2222-222222222103'::uuid END,
       CASE WHEN d.n % 7 = 0 THEN 'Intelligence' WHEN d.n % 9 = 0 THEN 'Consultancy only' ELSE 'Platform' END,
       false, NULL::text, -- db/163: the SAM Intelligence product below ticks them
       d.n IN (2, 6, 12),
       CASE d.n WHEN 2 THEN 'Red' WHEN 6 THEN 'Amber' WHEN 12 THEN 'Green' END,
       800 + d.n * 437,
       CURRENT_DATE + (d.n * 23 - 60),
       CASE WHEN d.n % 2 = 0 THEN '11111111-1111-1111-1111-111111111104'::uuid ELSE '11111111-1111-1111-1111-111111111103'::uuid END,
       '11111111-1111-1111-1111-111111111102'::uuid
FROM demo_accounts d
ON CONFLICT (account_id) DO NOTHING;

-- A second platform for a few of them (db/161); the main one is copied from the profile by the database
INSERT INTO samsync.account_platforms (account_id, platform)
SELECT d.id, 'Dex' FROM demo_accounts d WHERE d.n % 5 = 0
ON CONFLICT DO NOTHING;

-- HOT history for the HOT customers, plus one past spell
INSERT INTO samsync.hot_customer_periods (id, account_id, started_at, ended_at, level_at_start, started_by_user_id, ended_by_user_id, reason, resolution)
SELECT md5('demo-hot-' || d.n)::uuid, d.id, now() - (d.n || ' days')::interval, NULL::timestamptz,
       CASE d.n WHEN 2 THEN 'Red' WHEN 6 THEN 'Amber' ELSE 'Green' END,
       '11111111-1111-1111-1111-111111111102'::uuid, NULL::uuid,
       CASE d.n WHEN 2 THEN 'Renewal at risk after audit findings' WHEN 6 THEN 'Inventory gaps after data centre move' ELSE 'Executive escalation on reporting' END,
       NULL::text
FROM demo_accounts d WHERE d.n IN (2, 6, 12)
UNION ALL
SELECT md5('demo-hot-past-4')::uuid, d.id, now() - interval '120 days', now() - interval '75 days', 'Amber',
       '11111111-1111-1111-1111-111111111102'::uuid, '11111111-1111-1111-1111-111111111101'::uuid,
       'Agent rollout stalled', 'Agents redeployed and reporting again'
FROM demo_accounts d WHERE d.n = 4
ON CONFLICT (id) DO NOTHING;

-- Contacts: one lead contact each
INSERT INTO shared.contacts (id, account_id, full_name, email, job_role, account_permission, is_lead_contact)
SELECT md5('demo-contact-' || d.n)::uuid, d.id,
       (ARRAY['Avery Lin','Blake Moreno','Cameron Diaz-Hart','Devon Price','Emery Walsh','Finley Grant','Harper Stone','Indigo Hale','Jesse Kim'])[1 + d.n % 9],
       'contact' || d.n || '@' || lower(regexp_replace(d.name, '[^A-Za-z]', '', 'g')) || '.example',
       (ARRAY['ITAM Manager','SAM Specialist','IT Director','Procurement Lead'])[1 + d.n % 4],
       NULL, true
FROM demo_accounts d
ON CONFLICT (id) DO NOTHING;

-- Products on each account
INSERT INTO shared.account_products (id, account_id, product_id, order_ref, schedule, passed_aggregation_test, passed_portal_test)
SELECT md5('demo-ap-' || d.n)::uuid, d.id, p.id, 'ORD-DEMO-' || (1000 + d.n), 'Daily', d.n % 4 <> 0, d.n % 5 <> 0
FROM demo_accounts d
JOIN shared.products p ON p.product_name = CASE WHEN d.n <= 8 THEN 'Snow Atlas Core' ELSE 'Snow License Manager Core' END
UNION ALL
SELECT md5('demo-ap2-' || d.n)::uuid, d.id, p.id, 'ORD-DEMO-' || (2000 + d.n), 'Weekly', true, d.n % 3 <> 0
FROM demo_accounts d
JOIN shared.products p ON p.product_name = (ARRAY['SaaS Manager','Oracle Management Option','ServiceNow Connector'])[1 + d.n % 3]
WHERE d.n % 2 = 0
ON CONFLICT (id) DO NOTHING;

-- Renewals: spread from recently expired to over a year away, so triage has something in every bucket
INSERT INTO shared.account_renewals (id, account_id, billing_schedule, deal_length, start_date, end_date, license_count, is_expired, is_notice_served, note)
SELECT md5('demo-renewal-' || d.n)::uuid, d.id,
       (ARRAY['Annual','Quarterly','Upfront'])[1 + d.n % 3],
       (ARRAY['1 Year','3 Year','2 Year'])[1 + d.n % 3],
       CURRENT_DATE + (d.n * 23 - 60) - 365,
       CURRENT_DATE + (d.n * 23 - 60),
       500 + d.n * 250,
       d.n * 23 - 60 < 0,
       d.n % 4 = 0,
       CASE WHEN d.n * 23 - 60 BETWEEN 0 AND 90 THEN 'Renewal conversation booked' ELSE '' END
FROM demo_accounts d
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.renewal_products (renewal_id, account_product_id)
SELECT md5('demo-renewal-' || d.n)::uuid, md5('demo-ap-' || d.n)::uuid
FROM demo_accounts d
WHERE NOT EXISTS (SELECT 1 FROM shared.renewal_products rp
                  WHERE rp.renewal_id = md5('demo-renewal-' || d.n)::uuid AND rp.account_product_id = md5('demo-ap-' || d.n)::uuid);

-- Managed service is the SAM Intelligence product (db/163). Two in three have it, mostly on their renewal; those left off a
-- renewal show in Data quality
INSERT INTO shared.account_products (id, account_id, product_id)
SELECT md5('demo-mi-' || d.n)::uuid, d.id, p.id
FROM demo_accounts d
JOIN shared.products p ON p.product_name = 'SAM Intelligence'
WHERE d.n % 3 <> 0
  AND NOT EXISTS (SELECT 1 FROM shared.account_products ap WHERE ap.account_id = d.id AND ap.product_id = p.id)
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.renewal_products (renewal_id, account_product_id)
SELECT md5('demo-renewal-' || d.n)::uuid, md5('demo-mi-' || d.n)::uuid
FROM demo_accounts d
WHERE d.n % 5 <> 0 AND d.n * 23 - 60 >= 0
  AND EXISTS (SELECT 1 FROM shared.account_products ap WHERE ap.id = md5('demo-mi-' || d.n)::uuid)
ON CONFLICT DO NOTHING;

-- Cases: three per customer, a mix of open, in progress and closed; every fourth one is a vendor case
INSERT INTO shared.cases (id, account_id, contact_id, assigned_user_id, case_source, is_hot_case, case_number, vendor_name, vendor_case_ref,
    is_active, priority, state, short_description, description, opened_at, resolved_at, closed_at, is_vendor_case)
SELECT md5('demo-case-' || d.n || '-' || k)::uuid, d.id, md5('demo-contact-' || d.n)::uuid,
       (ARRAY['11111111-1111-1111-1111-111111111103','11111111-1111-1111-1111-111111111104','11111111-1111-1111-1111-111111111101']::uuid[])[k],
       CASE WHEN (d.n + k) % 4 = 0 THEN 'VendorEmail' ELSE 'ServiceNow' END,
       d.n IN (2, 6) AND k = 1,
       'CSDEMO' || lpad((d.n * 10 + k)::text, 5, '0'),
       CASE WHEN (d.n + k) % 4 = 0 THEN 'Flexera' END,
       CASE WHEN (d.n + k) % 4 = 0 THEN 'FLX-DEMO-' || (d.n * 10 + k) END,
       k < 3,
       'P' || (1 + (d.n + k) % 4),
       (ARRAY['Open','In Progress','Closed'])[k],
       (ARRAY['Agents not reporting after upgrade','Licence position report shows duplicates','Request for new user access',
              'Connector sync failing overnight','Inventory missing for virtual servers','Question about SaaS usage data'])[1 + (d.n + k) % 6],
       'Made-up demo case for ' || d.name || '.',
       now() - ((d.n + k * 5) || ' days')::interval,
       CASE WHEN k = 3 THEN now() - interval '2 days' END,
       CASE WHEN k = 3 THEN now() - interval '1 day' END,
       (d.n + k) % 4 = 0
FROM demo_accounts d CROSS JOIN generate_series(1, 3) AS k
ON CONFLICT (id) DO NOTHING;

-- Consultancy projects on two thirds of the customers
INSERT INTO samsync.consultancy_projects (id, account_id, consultant_user_id, project_name, status_code, work_type_code, estimated_hours,
    is_chargeable, is_invoiced, revenue, gross_profit, order_ref, booked_at)
SELECT md5('demo-project-' || d.n)::uuid, d.id,
       CASE WHEN d.n % 2 = 0 THEN '11111111-1111-1111-1111-111111111103'::uuid ELSE '11111111-1111-1111-1111-111111111101'::uuid END,
       d.name || ' ' || (ARRAY['Healthcheck','Buildsheet','Upgrade','Scoping'])[1 + d.n % 4],
       (ARRAY['New','In Progress','Awaiting Sign-Off','Completed'])[1 + d.n % 4],
       (ARRAY['Healthcheck','Buildsheet','Upgrade','Scoping'])[1 + d.n % 4],
       8 + (d.n % 5) * 8,
       d.n % 5 <> 0,
       d.n % 4 = 3,
       CASE WHEN d.n % 5 <> 0 THEN 1200 + d.n * 150 ELSE 0 END,
       CASE WHEN d.n % 5 <> 0 THEN 500 + d.n * 60 ELSE 0 END,
       'ORD-DEMO-' || (3000 + d.n),
       now() - ((d.n * 4) || ' days')::interval
FROM demo_accounts d
WHERE d.n % 3 <> 0
ON CONFLICT (id) DO NOTHING;

COMMIT;
