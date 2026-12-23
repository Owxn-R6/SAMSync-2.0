-- =============================================================================
-- 002_init_40_tables.sql
-- Unified SAMSync 2.0 + ORBIT PostgreSQL 16 Schema (40 Tables + 1 View)
-- Conforms to Database_Naming_Standards.md and SAMSync_Orbit_Data_Model_v1.md
-- =============================================================================

-- =============================================================================
-- SCHEMA 1: shared.* (13 Tables + 1 View)
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.users (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    entra_oid           uuid UNIQUE,
    full_name           text NOT NULL,
    email               citext NOT NULL,
    app_role            text NOT NULL DEFAULT 'ReadOnly',
    team_name           text,
    specialties         text,
    servicenow_user_id  text,
    signature_blob_uri  text,
    is_active           boolean NOT NULL DEFAULT true,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    archived_at         timestamptz,
    CONSTRAINT uq_users_email UNIQUE (email),
    CONSTRAINT ck_users_app_role CHECK (app_role IN ('Admin', 'Lead', 'Consultant', 'Support', 'CJT', 'ReadOnly'))
);

CREATE TABLE IF NOT EXISTS shared.user_preferences (
    user_id                       uuid PRIMARY KEY REFERENCES shared.users(id) ON DELETE CASCADE,
    is_morning_summary_enabled    boolean NOT NULL DEFAULT true,
    last_summary_sent_at          timestamptz,
    last_seen_whats_new_version   text,
    channels_json                 jsonb NOT NULL DEFAULT '{"inApp": true, "email": true, "teams": false}'::jsonb,
    dashboard_prefs_json          jsonb NOT NULL DEFAULT '{}'::jsonb,
    updated_at                    timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS shared.accounts (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name                    text NOT NULL,
    softcat_acct_code       text,
    servicenow_account_id   text,
    primary_snow_id         text,
    account_manager         text,
    billing_schedule        text,
    is_lapsed               boolean NOT NULL DEFAULT false,
    is_active               boolean NOT NULL DEFAULT true,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid REFERENCES shared.users(id),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid REFERENCES shared.users(id),
    archived_at             timestamptz
);

CREATE TABLE IF NOT EXISTS shared.account_identifiers (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid REFERENCES shared.accounts(id) ON DELETE SET NULL,
    identifier_type     text NOT NULL,
    identifier_value    text NOT NULL,
    external_name       text,
    site_scope          text,
    is_primary          boolean NOT NULL DEFAULT false,
    mapping_status      text NOT NULL DEFAULT 'Pending',
    first_seen_at       timestamptz NOT NULL DEFAULT now(),
    last_seen_at        timestamptz NOT NULL DEFAULT now(),
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz,
    CONSTRAINT uq_account_identifiers_type_value UNIQUE (identifier_type, identifier_value),
    CONSTRAINT ck_account_identifiers_type CHECK (identifier_type IN (
        'servicenow_account_id',
        'servicenow_acct_number',
        'snow_atlas_tenant_id',
        'snow_atlas_slug',
        'snow_slm_customer_id',
        'snow_slm_customer_name',
        'flexera_customer_id',
        'orbit_legacy_key',
        'dataverse_account_id'
    )),
    CONSTRAINT ck_account_identifiers_status CHECK (mapping_status IN ('Mapped', 'Pending', 'Ignored'))
);

CREATE TABLE IF NOT EXISTS shared.contacts (
    id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id                  uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    full_name                   text NOT NULL,
    email                       citext,
    job_role                    text,
    account_permission          text,
    snow_portal_username        text,
    application_invited_at      timestamptz,
    application_last_active_at  timestamptz,
    is_lead_contact             boolean NOT NULL DEFAULT false,
    is_imported_user            boolean NOT NULL DEFAULT false,
    servicenow_contact_id       text,
    last_document_id            uuid,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    created_by_user_id          uuid REFERENCES shared.users(id),
    updated_at                  timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id          uuid REFERENCES shared.users(id),
    archived_at                 timestamptz,
    CONSTRAINT ck_contacts_permission CHECK (
        account_permission IS NULL OR account_permission IN (
            'Viewer', 'Viewer with reports', 'User', 'Administrator', 'System Administrator', 'Licensing Administrator'
        )
    )
);

-- Dropped first: c.* grows when later scripts add contact columns (046), and CREATE OR REPLACE cannot rename view columns on a re-run
DROP VIEW IF EXISTS shared.v_contacts_with_hc_flag;
CREATE VIEW shared.v_contacts_with_hc_flag AS
SELECT
    c.*,
    (c.application_last_active_at IS NOT NULL AND c.application_last_active_at <= now() - interval '90 days') AS flag_on_hc
FROM shared.contacts c;

CREATE TABLE IF NOT EXISTS shared.platform_connections (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid REFERENCES shared.accounts(id) ON DELETE SET NULL,
    platform_type           text NOT NULL,
    connection_name         text NOT NULL,
    base_url                text,
    tenant_or_site_key      text,
    auth_mode               text NOT NULL,
    key_vault_secret_ref    text,
    is_spe_shared           boolean NOT NULL DEFAULT false,
    is_enabled              boolean NOT NULL DEFAULT true,
    last_tested_at          timestamptz,
    last_test_status        text,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid REFERENCES shared.users(id),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid REFERENCES shared.users(id),
    archived_at             timestamptz,
    CONSTRAINT ck_platform_connections_type CHECK (platform_type IN ('SnowAtlas', 'SnowSLM', 'Aternity', 'ServiceNow', 'MicrosoftGraph'))
);

CREATE TABLE IF NOT EXISTS shared.products (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    product_name        text NOT NULL,
    product_set         text NOT NULL,
    product_vendor      text NOT NULL,
    is_connector        boolean NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz,
    CONSTRAINT uq_products_product_name UNIQUE (product_name)
);

CREATE TABLE IF NOT EXISTS shared.account_products (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    product_id              uuid NOT NULL REFERENCES shared.products(id),
    order_ref               text,
    schedule                text,
    passed_aggregation_test boolean NOT NULL DEFAULT false,
    passed_portal_test      boolean NOT NULL DEFAULT false,
    testing_note            text,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid REFERENCES shared.users(id),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid REFERENCES shared.users(id),
    archived_at             timestamptz
);

CREATE TABLE IF NOT EXISTS shared.account_renewals (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    billing_schedule    text,
    deal_length         text,
    start_date          date NOT NULL,
    end_date            date NOT NULL,
    license_count       int NOT NULL DEFAULT 0,
    is_expired          boolean NOT NULL DEFAULT false,
    is_notice_served    boolean NOT NULL DEFAULT false,
    note                text,
    renewal_keys_json   jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz
);

CREATE TABLE IF NOT EXISTS shared.renewal_products (
    renewal_id          uuid NOT NULL REFERENCES shared.account_renewals(id) ON DELETE CASCADE,
    account_product_id  uuid NOT NULL REFERENCES shared.account_products(id) ON DELETE CASCADE,
    CONSTRAINT pk_renewal_products PRIMARY KEY (renewal_id, account_product_id)
);

CREATE TABLE IF NOT EXISTS shared.cases (
    id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id                  uuid REFERENCES shared.accounts(id) ON DELETE SET NULL,
    contact_id                  uuid REFERENCES shared.contacts(id) ON DELETE SET NULL,
    assigned_user_id            uuid REFERENCES shared.users(id),
    parent_case_id              uuid REFERENCES shared.cases(id),
    case_source                 text NOT NULL DEFAULT 'ServiceNow',
    is_hot_case                 boolean NOT NULL DEFAULT false,
    case_number                 text,
    servicenow_case_id          text,
    servicenow_opened_by_id     text,
    vendor_name                 text,
    vendor_case_ref             text,
    email_message_id            text,
    is_active                   boolean NOT NULL DEFAULT true,
    priority                    text,
    state                       text NOT NULL DEFAULT 'Open',
    assignment_group            text,
    short_description           text,
    description                 text,
    close_notes                 text,
    opened_at                   timestamptz NOT NULL DEFAULT now(),
    resolved_at                 timestamptz,
    closed_at                   timestamptz,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    created_by_user_id          uuid REFERENCES shared.users(id),
    updated_at                  timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id          uuid REFERENCES shared.users(id),
    archived_at                 timestamptz,
    CONSTRAINT uq_cases_case_number UNIQUE (case_number),
    CONSTRAINT uq_cases_servicenow_case_id UNIQUE (servicenow_case_id),
    CONSTRAINT ck_cases_source CHECK (case_source IN ('ServiceNow', 'VendorEmail', 'HOT'))
);

CREATE TABLE IF NOT EXISTS shared.timeline_notes (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    entity_type         text NOT NULL,
    entity_id           uuid NOT NULL,
    author_user_id      uuid REFERENCES shared.users(id),
    source_app          text NOT NULL DEFAULT 'samsync',
    body                text NOT NULL,
    attachments_json    jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    archived_at         timestamptz,
    CONSTRAINT ck_timeline_notes_source_app CHECK (source_app IN ('samsync', 'orbit'))
);

CREATE TABLE IF NOT EXISTS shared.audit_log (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    actor_user_id   uuid REFERENCES shared.users(id),
    source_app      text NOT NULL,
    action          text NOT NULL,
    entity_schema   text NOT NULL,
    entity_table    text NOT NULL,
    entity_id       uuid,
    diff_json       jsonb NOT NULL DEFAULT '{}'::jsonb,
    occurred_at     timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_audit_log_source_app CHECK (source_app IN ('samsync', 'orbit', 'automation', 'notification'))
);

-- =============================================================================
-- SCHEMA 2: platform.* (5 Tables — created before samsync.documents FK)
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.outbox_events (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    source_app      text NOT NULL,
    event_type      text NOT NULL,
    correlation_id  text NOT NULL,
    payload_json    jsonb NOT NULL DEFAULT '{}'::jsonb,
    status          text NOT NULL DEFAULT 'Pending',
    retry_count     int NOT NULL DEFAULT 0,
    last_error      text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    processed_at    timestamptz,
    CONSTRAINT ck_outbox_events_status CHECK (status IN ('Pending', 'Processing', 'Processed', 'DeadLetter'))
);

CREATE TABLE IF NOT EXISTS platform.notifications (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    recipient_user_id   uuid NOT NULL REFERENCES shared.users(id) ON DELETE CASCADE,
    source_app          text NOT NULL,
    event_type          text NOT NULL,
    dedupe_key          text,
    title               text NOT NULL,
    message             text NOT NULL,
    deep_link_url       text,
    is_read             boolean NOT NULL DEFAULT false,
    read_at             timestamptz,
    delivery_logs_json  jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at          timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_notifications_source_app CHECK (source_app IN ('samsync', 'orbit', 'platform'))
);

CREATE TABLE IF NOT EXISTS platform.generated_files (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    source_app              text NOT NULL,
    account_id              uuid REFERENCES shared.accounts(id) ON DELETE SET NULL,
    requested_by_user_id    uuid REFERENCES shared.users(id),
    artifact_type           text NOT NULL,
    status                  text NOT NULL DEFAULT 'Queued',
    progress_pct            int NOT NULL DEFAULT 0,
    blob_uri                text,
    secondary_blob_uri      text,
    metadata_json           jsonb NOT NULL DEFAULT '{}'::jsonb,
    requested_at            timestamptz NOT NULL DEFAULT now(),
    completed_at            timestamptz,
    CONSTRAINT ck_generated_files_type CHECK (artifact_type IN ('HealthcheckPdf', 'OrbitReportPdf', 'QbrPack', 'AtlasUsersZip')),
    CONSTRAINT ck_generated_files_status CHECK (status IN ('Queued', 'Running', 'Completed', 'Failed'))
);

CREATE TABLE IF NOT EXISTS platform.automation_job_runs (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    job_name        text NOT NULL,
    target_app      text NOT NULL,
    trigger_source  text NOT NULL DEFAULT 'Schedule',
    status          text NOT NULL DEFAULT 'Running',
    started_at      timestamptz NOT NULL DEFAULT now(),
    finished_at     timestamptz,
    summary_json    jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT ck_automation_job_runs_status CHECK (status IN ('Running', 'Succeeded', 'Failed'))
);

CREATE TABLE IF NOT EXISTS platform.sync_watermarks (
    id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    integration_name            text NOT NULL,
    run_id                      text,
    status                      text NOT NULL DEFAULT 'Idle',
    last_attempt_at             timestamptz,
    last_successful_sync_at     timestamptz,
    retrieved_record_count      int NOT NULL DEFAULT 0,
    upserted_record_count       int NOT NULL DEFAULT 0,
    error_details               text,
    updated_at                  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_sync_watermarks_integration UNIQUE (integration_name)
);

-- =============================================================================
-- SCHEMA 3: samsync.* (13 Tables)
-- =============================================================================

CREATE TABLE IF NOT EXISTS samsync.lookup_catalog (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    category        text NOT NULL,
    code            text NOT NULL,
    display_name    text NOT NULL,
    sort_order      int NOT NULL DEFAULT 0,
    is_active       boolean NOT NULL DEFAULT true,
    metadata_json   jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_lookup_catalog_category_code UNIQUE (category, code)
);

CREATE TABLE IF NOT EXISTS samsync.account_profiles (
    account_id                      uuid PRIMARY KEY REFERENCES shared.accounts(id) ON DELETE CASCADE,
    platform_lookup_id              uuid REFERENCES samsync.lookup_catalog(id),
    platform_location_lookup_id     uuid REFERENCES samsync.lookup_catalog(id),
    customer_type                   text NOT NULL DEFAULT 'Platform',
    is_managed_service              boolean NOT NULL DEFAULT false,
    managed_service_type            text,
    is_hot_customer                 boolean NOT NULL DEFAULT false,
    hot_level_code                  text,
    device_count                    int NOT NULL DEFAULT 0,
    next_renewal_date               date,
    sam_support_user_id             uuid REFERENCES shared.users(id),
    intel_analyst_user_id           uuid REFERENCES shared.users(id),
    l3_escalation_user_id           uuid REFERENCES shared.users(id),
    itxm_specialist_user_id         uuid REFERENCES shared.users(id),
    intel_flags_json                jsonb NOT NULL DEFAULT '{}'::jsonb,
    intel_vendors_json              jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at                      timestamptz NOT NULL DEFAULT now(),
    created_by_user_id              uuid REFERENCES shared.users(id),
    updated_at                      timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id              uuid REFERENCES shared.users(id),
    archived_at                     timestamptz,
    CONSTRAINT ck_account_profiles_customer_type CHECK (customer_type IN ('Platform', 'Intelligence', 'Consultancy only'))
);

CREATE TABLE IF NOT EXISTS samsync.software_versions (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    product_id          uuid REFERENCES shared.products(id) ON DELETE SET NULL,
    component_type      text NOT NULL DEFAULT 'Application',
    os_name             text,
    version_string      text NOT NULL,
    major_version       int NOT NULL DEFAULT 0,
    minor_version       int NOT NULL DEFAULT 0,
    patch_version       int NOT NULL DEFAULT 0,
    version_sort        bigint GENERATED ALWAYS AS (
                            major_version::bigint * 1000000 + minor_version::bigint * 1000 + patch_version::bigint
                        ) STORED,
    released_date       date,
    is_latest           boolean NOT NULL DEFAULT false,
    is_supported        boolean NOT NULL DEFAULT true,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    archived_at         timestamptz,
    CONSTRAINT ck_software_versions_component CHECK (component_type IN ('Application', 'Agent', 'Extender'))
);

CREATE TABLE IF NOT EXISTS samsync.consultancy_projects (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    consultant_user_id  uuid REFERENCES shared.users(id),
    project_name        text NOT NULL,
    status_code         text NOT NULL DEFAULT 'New',
    work_type_code      text NOT NULL DEFAULT 'Healthcheck',
    estimated_hours     int NOT NULL DEFAULT 0,
    is_chargeable       boolean NOT NULL DEFAULT true,
    is_invoiced         boolean NOT NULL DEFAULT false,
    revenue             numeric(12,2) NOT NULL DEFAULT 0,
    gross_profit        numeric(12,2) NOT NULL DEFAULT 0,
    currency_code       char(3) NOT NULL DEFAULT 'GBP',
    order_ref           text,
    po_ref              text,
    sow_name            text,
    booked_at           timestamptz,
    description         text,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz
);

CREATE TABLE IF NOT EXISTS samsync.documents (
    id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id                  uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    project_id                  uuid REFERENCES samsync.consultancy_projects(id) ON DELETE SET NULL,
    consultant_user_id          uuid REFERENCES shared.users(id),
    generated_file_id           uuid REFERENCES platform.generated_files(id) ON DELETE SET NULL,
    document_name               text NOT NULL,
    document_date               date NOT NULL DEFAULT CURRENT_DATE,
    status                      text NOT NULL DEFAULT 'Draft',
    document_format             text NOT NULL DEFAULT 'Classic Snow Healthcheck',
    in_hours_days               numeric(6,2) NOT NULL DEFAULT 0,
    out_of_hours_days           numeric(6,2) NOT NULL DEFAULT 0,
    total_consultancy_days      numeric(6,2) GENERATED ALWAYS AS (in_hours_days + out_of_hours_days) STORED,
    portal_url                  text,
    portal_auth_method          text DEFAULT 'SSO',
    inventoried_devices         int NOT NULL DEFAULT 0,
    compliant_applications      int NOT NULL DEFAULT 0,
    overlicensed_applications   int NOT NULL DEFAULT 0,
    underlicensed_applications  int NOT NULL DEFAULT 0,
    support_cases_12m           int NOT NULL DEFAULT 0,
    generated_pdf_blob_uri      text,
    included_product_ids_json   jsonb NOT NULL DEFAULT '[]'::jsonb,
    section_flags_json          jsonb NOT NULL DEFAULT '{}'::jsonb,
    signoff_json                jsonb NOT NULL DEFAULT '{}'::jsonb,
    assessment_metrics_json     jsonb NOT NULL DEFAULT '{}'::jsonb,
    currencies_json             jsonb NOT NULL DEFAULT '[]'::jsonb,
    agents_json                 jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    created_by_user_id          uuid REFERENCES shared.users(id),
    updated_at                  timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id          uuid REFERENCES shared.users(id),
    archived_at                 timestamptz,
    CONSTRAINT ck_documents_status CHECK (status IN ('Draft', 'Final'))
);

CREATE TABLE IF NOT EXISTS samsync.consultancy_tasks (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id          uuid REFERENCES samsync.consultancy_projects(id) ON DELETE CASCADE,
    document_id         uuid REFERENCES samsync.documents(id) ON DELETE SET NULL,
    assigned_user_id    uuid REFERENCES shared.users(id),
    task_name           text NOT NULL,
    status_code         text NOT NULL DEFAULT 'New',
    estimated_hours     int NOT NULL DEFAULT 0,
    booked_at           timestamptz,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz
);

CREATE TABLE IF NOT EXISTS samsync.document_recommendations (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    document_id         uuid NOT NULL REFERENCES samsync.documents(id) ON DELETE CASCADE,
    severity            text NOT NULL,
    title               text NOT NULL,
    comment             text NOT NULL,
    sort_order          int NOT NULL DEFAULT 0,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz
);

CREATE TABLE IF NOT EXISTS samsync.document_section_definitions (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    section_name            text NOT NULL,
    section_category        text NOT NULL,
    sort_order              int NOT NULL DEFAULT 0,
    section_description     text,
    is_active               boolean NOT NULL DEFAULT true,
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_document_section_definitions_name UNIQUE (section_name)
);

CREATE TABLE IF NOT EXISTS samsync.master_servers (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid REFERENCES shared.accounts(id) ON DELETE SET NULL,
    connection_id           uuid REFERENCES shared.platform_connections(id) ON DELETE SET NULL,
    latest_document_id      uuid REFERENCES samsync.documents(id) ON DELETE SET NULL,
    server_name             text NOT NULL,
    server_owner            text NOT NULL DEFAULT 'Softcat Owned',
    server_purpose          text NOT NULL DEFAULT 'SLM',
    app_version             text,
    operating_system        text,
    cpu_spec                text,
    ram_gb                  int NOT NULL DEFAULT 0,
    disk_storage_summary    text,
    backup_method           text DEFAULT 'Druva',
    backup_frequency        text,
    backup_retention_period text,
    hw_spec_rag             text NOT NULL DEFAULT 'Green',
    hw_spec_comment         text,
    app_version_rag         text NOT NULL DEFAULT 'Green',
    app_version_comment     text,
    overall_rag             text NOT NULL DEFAULT 'Green',
    latest_cpu_usage_pct    numeric(5,2),
    latest_ram_usage_gb     numeric(8,2),
    drives_json             jsonb NOT NULL DEFAULT '[]'::jsonb,
    services_json           jsonb NOT NULL DEFAULT '[]'::jsonb,
    automations_json        jsonb NOT NULL DEFAULT '[]'::jsonb,
    last_telemetry_at       timestamptz,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid REFERENCES shared.users(id),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid REFERENCES shared.users(id),
    archived_at             timestamptz,
    CONSTRAINT uq_master_servers_server_name UNIQUE (server_name),
    CONSTRAINT ck_master_servers_rag CHECK (
        hw_spec_rag IN ('Green', 'Amber', 'Red')
        AND app_version_rag IN ('Green', 'Amber', 'Red')
        AND overall_rag IN ('Green', 'Amber', 'Red')
    )
);

CREATE TABLE IF NOT EXISTS samsync.server_performance_logs (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    server_id       uuid NOT NULL REFERENCES samsync.master_servers(id) ON DELETE CASCADE,
    checked_in_at   timestamptz NOT NULL DEFAULT now(),
    cpu_usage_pct   numeric(5,2) NOT NULL,
    ram_usage_gb    numeric(8,2) NOT NULL
);

CREATE TABLE IF NOT EXISTS samsync.contact_imports (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    document_id             uuid REFERENCES samsync.documents(id) ON DELETE SET NULL,
    import_name             text NOT NULL,
    status                  text NOT NULL DEFAULT 'Pending',
    source_file_blob_uri    text NOT NULL,
    imported_count          int NOT NULL DEFAULT 0,
    failed_count            int NOT NULL DEFAULT 0,
    import_log              text,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid REFERENCES shared.users(id),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid REFERENCES shared.users(id),
    archived_at             timestamptz,
    CONSTRAINT ck_contact_imports_status CHECK (status IN ('Pending', 'Processing', 'Complete', 'Failed'))
);

CREATE TABLE IF NOT EXISTS samsync.staging_contacts (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    import_id           uuid NOT NULL REFERENCES samsync.contact_imports(id) ON DELETE CASCADE,
    row_number          int NOT NULL,
    first_name          text,
    last_name           text,
    email               citext,
    company_name        text,
    role                text,
    username            text,
    import_action       text NOT NULL DEFAULT 'Create',
    validation_status   text NOT NULL DEFAULT 'Valid',
    validation_message  text,
    matched_contact_id  uuid REFERENCES shared.contacts(id) ON DELETE SET NULL,
    created_contact_id  uuid REFERENCES shared.contacts(id) ON DELETE SET NULL,
    created_at          timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS samsync.feedback_items (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    item_type               text NOT NULL,
    title                   text NOT NULL,
    description             text NOT NULL,
    is_repeatable           boolean NOT NULL DEFAULT false,
    severity_or_priority    text NOT NULL DEFAULT 'Medium',
    created_by_user_id      uuid REFERENCES shared.users(id),
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    archived_at             timestamptz,
    CONSTRAINT ck_feedback_items_type CHECK (item_type IN ('Bug', 'Feature'))
);

-- =============================================================================
-- SCHEMA 4: orbit.* (9 Tables)
-- =============================================================================

CREATE TABLE IF NOT EXISTS orbit.account_settings (
    account_id          uuid PRIMARY KEY REFERENCES shared.accounts(id) ON DELETE CASCADE,
    muted_until         timestamptz,
    mute_reason         text,
    is_lapsed_archived  boolean NOT NULL DEFAULT false,
    updated_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS orbit.configurations (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    config_key          text NOT NULL,
    environment_stage   text NOT NULL DEFAULT 'Production',
    is_active           boolean NOT NULL DEFAULT true,
    value_json          jsonb NOT NULL DEFAULT '{}'::jsonb,
    updated_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_configurations_key_stage UNIQUE (config_key, environment_stage),
    CONSTRAINT ck_configurations_stage CHECK (environment_stage IN ('Staging', 'Production'))
);

CREATE TABLE IF NOT EXISTS orbit.engagement_snapshots (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    snapshot_date           date NOT NULL DEFAULT CURRENT_DATE,
    engagement_score        numeric(5,2) NOT NULL DEFAULT 0,
    setup_depth_score       numeric(5,2) NOT NULL DEFAULT 0,
    data_json               jsonb NOT NULL DEFAULT '{}'::jsonb,
    commercial_json         jsonb NOT NULL DEFAULT '{}'::jsonb,
    history_json            jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at              timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_engagement_snapshots_account_date UNIQUE (account_id, snapshot_date)
);

CREATE TABLE IF NOT EXISTS orbit.engagement_plans (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    owner_user_id       uuid REFERENCES shared.users(id),
    title               text NOT NULL,
    status              text NOT NULL DEFAULT 'Active',
    generated_case_text text,
    plan_items_json     jsonb NOT NULL DEFAULT '[]'::jsonb,
    outcomes_json       jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at          timestamptz NOT NULL DEFAULT now(),
    created_by_user_id  uuid REFERENCES shared.users(id),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id  uuid REFERENCES shared.users(id),
    archived_at         timestamptz
);

CREATE TABLE IF NOT EXISTS orbit.platform_checks (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    connection_id           uuid REFERENCES shared.platform_connections(id) ON DELETE SET NULL,
    source_platform         text NOT NULL,
    status                  text NOT NULL DEFAULT 'Healthy',
    checked_at              timestamptz NOT NULL DEFAULT now(),
    stale_device_count      int NOT NULL DEFAULT 0,
    quarantine_count        int NOT NULL DEFAULT 0,
    summary_json            jsonb NOT NULL DEFAULT '{}'::jsonb,
    extender_agents_json    jsonb NOT NULL DEFAULT '[]'::jsonb,
    detail_json             jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT ck_platform_checks_source CHECK (source_platform IN ('SnowAtlas', 'SnowSLM', 'Aternity'))
);

CREATE TABLE IF NOT EXISTS orbit.signals (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id          uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    platform_check_id   uuid REFERENCES orbit.platform_checks(id) ON DELETE SET NULL,
    signal_key          text NOT NULL,
    severity            text NOT NULL DEFAULT 'Amber',
    status              text NOT NULL DEFAULT 'Open',
    title               text NOT NULL,
    recommended_action  text,
    payload_json        jsonb NOT NULL DEFAULT '{}'::jsonb,
    detected_at         timestamptz NOT NULL DEFAULT now(),
    resolved_at         timestamptz,
    CONSTRAINT ck_signals_severity CHECK (severity IN ('Green', 'Amber', 'Red'))
);

CREATE TABLE IF NOT EXISTS orbit.account_metrics_daily (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    account_id              uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    connection_id           uuid REFERENCES shared.platform_connections(id) ON DELETE SET NULL,
    metric_date             date NOT NULL,
    source_platform         text NOT NULL,
    total_device_count      int NOT NULL DEFAULT 0,
    active_device_count     int NOT NULL DEFAULT 0,
    stale_device_count      int NOT NULL DEFAULT 0,
    tech_health_score       numeric(5,2),
    engagement_score        numeric(5,2),
    breakdown_json          jsonb NOT NULL DEFAULT '{}'::jsonb,
    CONSTRAINT uq_account_metrics_daily_key UNIQUE (account_id, metric_date, source_platform)
);

CREATE TABLE IF NOT EXISTS orbit.campaigns (
    id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name                    text NOT NULL,
    campaign_type           text NOT NULL,
    status                  text NOT NULL DEFAULT 'Active',
    owner_user_id           uuid REFERENCES shared.users(id),
    target_criteria_json    jsonb NOT NULL DEFAULT '{}'::jsonb,
    started_at              timestamptz,
    ended_at                timestamptz,
    created_at              timestamptz NOT NULL DEFAULT now(),
    created_by_user_id      uuid REFERENCES shared.users(id),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by_user_id      uuid REFERENCES shared.users(id),
    archived_at             timestamptz
);

CREATE TABLE IF NOT EXISTS orbit.campaign_accounts (
    campaign_id     uuid NOT NULL REFERENCES orbit.campaigns(id) ON DELETE CASCADE,
    account_id      uuid NOT NULL REFERENCES shared.accounts(id) ON DELETE CASCADE,
    status          text NOT NULL DEFAULT 'Targeted',
    notes           text,
    updated_at      timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT pk_campaign_accounts PRIMARY KEY (campaign_id, account_id)
);

-- =============================================================================
-- INDEXES (B-Tree & JSONB GIN)
-- =============================================================================

CREATE INDEX IF NOT EXISTS ix_account_identifiers_account_id ON shared.account_identifiers (account_id);
CREATE INDEX IF NOT EXISTS ix_cases_account_id_active ON shared.cases (account_id, is_active);
CREATE INDEX IF NOT EXISTS ix_timeline_notes_entity ON shared.timeline_notes (entity_type, entity_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_outbox_events_status_created ON platform.outbox_events (status, created_at);
CREATE INDEX IF NOT EXISTS ix_notifications_recipient_read ON platform.notifications (recipient_user_id, is_read, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_server_performance_logs_server_checked_in ON samsync.server_performance_logs (server_id, checked_in_at DESC);
CREATE INDEX IF NOT EXISTS ix_documents_assessment_metrics_gin ON samsync.documents USING gin (assessment_metrics_json);
CREATE INDEX IF NOT EXISTS ix_platform_checks_account_checked ON orbit.platform_checks (account_id, checked_at DESC);
CREATE INDEX IF NOT EXISTS ix_account_metrics_daily_account_date ON orbit.account_metrics_daily (account_id, metric_date DESC);

-- =============================================================================
-- ROLE GRANTS
-- =============================================================================

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA shared TO role_samsync_api, role_orbit_api;
GRANT SELECT ON ALL TABLES IN SCHEMA shared TO role_notify_engine, role_auto_engine, role_bi_ro;

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA samsync TO role_samsync_api;
GRANT SELECT ON ALL TABLES IN SCHEMA samsync TO role_bi_ro;

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA orbit TO role_orbit_api;
GRANT SELECT ON ALL TABLES IN SCHEMA orbit TO role_bi_ro;

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA platform TO role_notify_engine, role_auto_engine;
GRANT SELECT, INSERT ON platform.outbox_events, platform.generated_files TO role_samsync_api, role_orbit_api;
GRANT SELECT ON platform.notifications TO role_samsync_api, role_orbit_api;
