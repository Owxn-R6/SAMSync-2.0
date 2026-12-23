-- =============================================================================
-- 003_seed_dev_data.sql
-- Idempotent synthetic dev dataset for $0 Azure Dev & local testing.
-- Zero real customer PII or secrets.
-- =============================================================================

BEGIN;

DO $$
BEGIN
    -- Issue #140: made-up data belongs only in the demo database (apply-db.ps1 -Demo).
    IF current_database() NOT LIKE '%demo%' THEN
        RAISE EXCEPTION '003_seed_dev_data.sql only runs against a demo database, not %', current_database();
    END IF;
END $$;

-- 1. Six Dev Users covering all 6 Unified RBAC roles
INSERT INTO shared.users (id, full_name, email, app_role, team_name, specialties, servicenow_user_id)
VALUES
    ('11111111-1111-1111-1111-111111111101', 'Alex Morgan',   'alex.morgan@dev.example',   'Admin',      'SAM Technical',     'Platform & Architecture', 'sn-usr-001'),
    ('11111111-1111-1111-1111-111111111102', 'Samira Patel',  'samira.patel@dev.example',  'Lead',       'SAM Intelligence',  'Atlas & Engagement',      'sn-usr-002'),
    ('11111111-1111-1111-1111-111111111103', 'Jordan Reed',   'jordan.reed@dev.example',   'Consultant', 'SAM Technical',     'Healthcheck & Build',     'sn-usr-003'),
    ('11111111-1111-1111-1111-111111111104', 'Casey Brooks',  'casey.brooks@dev.example',  'Support',    'SAM Support',       'Hosted SLM & Telemetry',  'sn-usr-004'),
    ('11111111-1111-1111-1111-111111111105', 'Taylor Green',  'taylor.green@dev.example',  'CJT',        'Customer Journey',  'Invoicing & Scheduling',  'sn-usr-005'),
    ('11111111-1111-1111-1111-111111111106', 'Riley Quinn',   'riley.quinn@dev.example',   'ReadOnly',   'Observer',          'Reporting',               NULL)
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.user_preferences (user_id, is_morning_summary_enabled, last_seen_whats_new_version)
VALUES
    ('11111111-1111-1111-1111-111111111101', true, '2.0.0-dev'),
    ('11111111-1111-1111-1111-111111111102', true, '2.0.0-dev')
ON CONFLICT (user_id) DO NOTHING;

-- 2. Lookup Catalog (Platforms, Locations, Consultancy, HOT, Cases, Vendors)
INSERT INTO samsync.lookup_catalog (id, category, code, display_name, sort_order, metadata_json)
VALUES
    ('22222222-2222-2222-2222-222222222101', 'Platform',         'snow_atlas',     'Snow Atlas',          1, '{"vendor": "Flexera / Snow"}'::jsonb),
    ('22222222-2222-2222-2222-222222222102', 'Platform',         'snow_slm',       'Snow License Manager',2, '{"vendor": "Flexera / Snow"}'::jsonb),
    ('22222222-2222-2222-2222-222222222103', 'PlatformLocation', 'uk_hosted',      'Softcat UK Hosted',   1, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222104', 'PlatformLocation', 'eu_saas',        'Atlas EU Cloud',      2, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222105', 'ConsultancyStatus','InProgress',     'In Progress',         1, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222106', 'ConsultancyStatus','Completed',      'Completed',           2, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222107', 'ConsultancyWork',  'Healthcheck',    'Healthcheck',         1, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222108', 'ConsultancyWork',  'Migration',      'Migration',           2, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222109', 'HOTLevel',         'P1_Executive',   'P1 Executive',        1, '{}'::jsonb),
    ('22222222-2222-2222-2222-222222222110', 'IntelVendor',      'Microsoft',      'Microsoft',           1, '{}'::jsonb)
ON CONFLICT (category, code) DO NOTHING;

-- 3. Three Synthetic Dev Accounts + Crosswalk Identifiers
INSERT INTO shared.accounts (id, name, softcat_acct_code, servicenow_account_id, primary_snow_id, account_manager, billing_schedule)
VALUES
    ('33333333-3333-3333-3333-333333333101', 'Northstar Logistics Ltd (Dev)', 'ACCT-10421', 'sn-acct-9001', 'atlas-tenant-northstar', 'Jamie Ellis', 'Annual'),
    ('33333333-3333-3333-3333-333333333102', 'Caledonia Health Group (Dev)',  'ACCT-20819', 'sn-acct-9002', 'slm-cust-caledonia',     'Priya Shah',  'Annual'),
    ('33333333-3333-3333-3333-333333333103', 'Meridian Retail PLC (Dev)',     'ACCT-30912', 'sn-acct-9003', 'atlas-tenant-meridian',  'Jamie Ellis', 'Quarterly')
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.account_identifiers (id, account_id, identifier_type, identifier_value, external_name, site_scope, is_primary, mapping_status)
VALUES
    ('44444444-4444-4444-4444-444444444101', '33333333-3333-3333-3333-333333333101', 'snow_atlas_tenant_id',  'atlas-tenant-northstar', 'Northstar Atlas EU', NULL, true,  'Mapped'),
    ('44444444-4444-4444-4444-444444444102', '33333333-3333-3333-3333-333333333101', 'snow_slm_customer_id',  'slm-legacy-northstar',   'Northstar Legacy SPE', 'spe-uk-01', false, 'Mapped'),
    ('44444444-4444-4444-4444-444444444103', '33333333-3333-3333-3333-333333333102', 'snow_slm_customer_id',  'slm-cust-caledonia',     'Caledonia Dedicated', 'ded-caledonia', true, 'Mapped'),
    ('44444444-4444-4444-4444-444444444104', '33333333-3333-3333-3333-333333333103', 'servicenow_account_id', 'sn-acct-9003',           'Meridian Retail', NULL, true, 'Mapped')
ON CONFLICT (identifier_type, identifier_value) DO NOTHING;

INSERT INTO shared.contacts (id, account_id, full_name, email, job_role, account_permission, snow_portal_username, is_lead_contact, servicenow_contact_id)
VALUES
    ('55555555-5555-5555-5555-555555555101', '33333333-3333-3333-3333-333333333101', 'Hannah Cole',  'hannah.cole@northstar.dev.example',  'ITAM Manager',   'System Administrator', 'hcole_atlas', true,  'sn-cnt-101'),
    ('55555555-5555-5555-5555-555555555102', '33333333-3333-3333-3333-333333333102', 'David Fraser', 'david.fraser@caledonia.dev.example', 'SAM Specialist', 'Licensing Administrator', 'dfraser',     true,  'sn-cnt-102')
ON CONFLICT (id) DO NOTHING;

-- 4. Platform Connections (Key Vault references only - zero secrets)
INSERT INTO shared.platform_connections (id, account_id, platform_type, connection_name, base_url, tenant_or_site_key, auth_mode, key_vault_secret_ref, is_spe_shared)
VALUES
    ('66666666-6666-6666-6666-666666666101', '33333333-3333-3333-3333-333333333101', 'SnowAtlas', 'Northstar Snow Atlas EU', 'https://eu.snowsoftware.example', 'atlas-tenant-northstar', 'OAuthClientCredentials', 'kv-atlas-northstar-secret', false),
    ('66666666-6666-6666-6666-666666666102', '33333333-3333-3333-3333-333333333102', 'SnowSLM',   'Caledonia Dedicated SLM', 'https://slm-cal.dev.example',     'ded-caledonia',          'Basic',                  'kv-slm-caledonia-secret', false)
ON CONFLICT (id) DO NOTHING;

-- 5. Products, Renewals & Unified Cases
INSERT INTO shared.products (id, product_name, product_set, product_vendor, is_connector)
VALUES
    ('77777777-7777-7777-7777-777777777101', 'Snow Atlas Core',            'Platform',  'Flexera / Snow', false),
    ('77777777-7777-7777-7777-777777777102', 'Microsoft 365 SIM Connector','Connector', 'Flexera / Snow', true)
ON CONFLICT (product_name) DO NOTHING;

INSERT INTO shared.account_products (id, account_id, product_id, order_ref, schedule, passed_aggregation_test, passed_portal_test)
VALUES
    ('78787878-7878-7878-7878-787878787101', '33333333-3333-3333-3333-333333333101', '77777777-7777-7777-7777-777777777101', 'ORD-2026-441', 'Daily 02:00Z', true, true),
    ('78787878-7878-7878-7878-787878787102', '33333333-3333-3333-3333-333333333101', '77777777-7777-7777-7777-777777777102', 'ORD-2026-442', 'Daily 03:00Z', true, true)
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.account_renewals (id, account_id, billing_schedule, deal_length, start_date, end_date, license_count, is_expired, is_notice_served, note)
VALUES
    ('79797979-7979-7979-7979-797979797101', '33333333-3333-3333-3333-333333333101', 'Annual', '3 Year', '2025-04-01', '2028-03-31', 4200, false, false, 'Atlas migration renewal bundle'),
    ('79797979-7979-7979-7979-797979797102', '33333333-3333-3333-3333-333333333102', 'Annual', '1 Year', '2026-01-15', '2027-01-14', 1850, false, true,  'Renewal review scheduled')
ON CONFLICT (id) DO NOTHING;

INSERT INTO shared.cases (id, account_id, contact_id, assigned_user_id, case_source, is_hot_case, case_number, servicenow_case_id, vendor_name, vendor_case_ref, is_active, priority, state, assignment_group, short_description)
VALUES
    ('80808080-8080-8080-8080-808080808101', '33333333-3333-3333-3333-333333333101', '55555555-5555-5555-5555-555555555101', '11111111-1111-1111-1111-111111111104', 'ServiceNow', false, 'CS0091201', 'sn-case-001', NULL, NULL, true, 'P2', 'In Progress', 'Asset Intelligence: SAM Technical', 'Atlas Extender agent heartbeat delay'),
    ('80808080-8080-8080-8080-808080808102', '33333333-3333-3333-3333-333333333102', '55555555-5555-5555-5555-555555555102', '11111111-1111-1111-1111-111111111104', 'HOT',        true,  'HOT-2026-09', NULL, 'Flexera', 'FLX-88210', true, 'P1', 'Escalated', 'Asset Intelligence: SAM Technical', 'Dedicated SLM DUJ stalled > 24h')
ON CONFLICT (id) DO NOTHING;

-- 6. SAMSync Profile, Consultancy, Document & Master Server Samples
INSERT INTO samsync.account_profiles (account_id, platform_lookup_id, platform_location_lookup_id, customer_type, is_managed_service, managed_service_type, is_hot_customer, device_count, next_renewal_date, sam_support_user_id, intel_analyst_user_id)
VALUES
    ('33333333-3333-3333-3333-333333333101', '22222222-2222-2222-2222-222222222101', '22222222-2222-2222-2222-222222222104', 'Platform', true, 'Tier 1',        false, 4120, '2028-03-31', '11111111-1111-1111-1111-111111111104', '11111111-1111-1111-1111-111111111102'),
    ('33333333-3333-3333-3333-333333333102', '22222222-2222-2222-2222-222222222102', '22222222-2222-2222-2222-222222222103', 'Platform', true, 'Tier 2',        true,  1790, '2027-01-14', '11111111-1111-1111-1111-111111111104', '11111111-1111-1111-1111-111111111102')
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO samsync.consultancy_projects (id, account_id, consultant_user_id, project_name, status_code, work_type_code, estimated_hours, is_chargeable, is_invoiced, revenue, gross_profit, order_ref)
VALUES
    ('90909090-9090-9090-9090-909090909101', '33333333-3333-3333-3333-333333333101', '11111111-1111-1111-1111-111111111103', 'Northstar Q4 Atlas Healthcheck', 'InProgress', 'Healthcheck', 24, true, false, 4200.00, 2900.00, 'ORD-2026-441')
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.documents (id, account_id, project_id, consultant_user_id, document_name, status, document_format, in_hours_days, out_of_hours_days, inventoried_devices, compliant_applications)
VALUES
    ('91919191-9191-9191-9191-919191919101', '33333333-3333-3333-3333-333333333101', '90909090-9090-9090-9090-909090909101', '11111111-1111-1111-1111-111111111103', 'Northstar Atlas Healthcheck Dec 2026', 'Draft', 'Atlas Healthcheck', 2.5, 0.5, 4120, 318)
ON CONFLICT (id) DO NOTHING;

INSERT INTO samsync.master_servers (id, account_id, connection_id, latest_document_id, server_name, server_owner, server_purpose, app_version, operating_system, ram_gb, hw_spec_rag, app_version_rag, overall_rag, latest_cpu_usage_pct, latest_ram_usage_gb)
VALUES
    ('92929292-9292-9292-9292-929292929101', '33333333-3333-3333-3333-333333333102', '66666666-6666-6666-6666-666666666102', NULL, 'CAL-SLM-01.dev.internal', 'Softcat Owned', 'SLM', '9.36.0', 'Windows Server 2022', 64, 'Green', 'Green', 'Green', 34.50, 28.40)
ON CONFLICT (server_name) DO NOTHING;

-- 7. ORBIT Dev Samples & Platform State
INSERT INTO orbit.account_settings (account_id, is_lapsed_archived, updated_by_user_id)
VALUES
    ('33333333-3333-3333-3333-333333333101', false, '11111111-1111-1111-1111-111111111102')
ON CONFLICT (account_id) DO NOTHING;

INSERT INTO orbit.configurations (id, config_key, environment_stage, is_active, value_json, updated_by_user_id)
VALUES
    ('a1a1a1a1-a1a1-a1a1-a1a1-a1a1a1a1a101', 'engagement.scoring.weights', 'Production', true, '{"adoption": 0.4, "health": 0.35, "commercial": 0.25}'::jsonb, '11111111-1111-1111-1111-111111111102')
ON CONFLICT (config_key, environment_stage) DO NOTHING;

INSERT INTO orbit.platform_checks (id, account_id, connection_id, source_platform, status, stale_device_count, quarantine_count, summary_json)
VALUES
    ('a2a2a2a2-a2a2-a2a2-a2a2-a2a2a2a2a101', '33333333-3333-3333-3333-333333333101', '66666666-6666-6666-6666-666666666101', 'SnowAtlas', 'Amber', 112, 48, '{"totalDevices": 4120}'::jsonb)
ON CONFLICT (id) DO NOTHING;

INSERT INTO orbit.signals (id, account_id, platform_check_id, signal_key, severity, status, title, recommended_action)
VALUES
    ('a3a3a3a3-a3a3-a3a3-a3a3-a3a3a3a3a101', '33333333-3333-3333-3333-333333333101', 'a2a2a2a2-a2a2-a2a2-a2a2-a2a2a2a2a101', 'atlas.stale_devices', 'Amber', 'Open', '112 devices inactive > 30 days', 'Review stale AD devices prior to Q4 Healthcheck')
ON CONFLICT (id) DO NOTHING;

INSERT INTO platform.notifications (id, recipient_user_id, source_app, event_type, dedupe_key, title, message, deep_link_url)
VALUES
    ('b1b1b1b1-b1b1-b1b1-b1b1-b1b1b1b1b101', '11111111-1111-1111-1111-111111111102', 'orbit', 'orbit.health.signal_raised', 'signal-a3a3a3a3', 'Atlas Stale Devices Alert', 'Northstar Logistics has 112 stale devices.', '/accounts/33333333-3333-3333-3333-333333333101')
ON CONFLICT (id) DO NOTHING;

INSERT INTO platform.sync_watermarks (id, integration_name, status, retrieved_record_count, upserted_record_count)
VALUES
    ('b2b2b2b2-b2b2-b2b2-b2b2-b2b2b2b2b101', 'servicenow.cases', 'Idle', 0, 0),
    ('b2b2b2b2-b2b2-b2b2-b2b2-b2b2b2b2b102', 'orbit.snow_atlas.poll', 'Idle', 0, 0)
ON CONFLICT (integration_name) DO NOTHING;

COMMIT;
