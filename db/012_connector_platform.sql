-- =============================================================================
-- 012_connector_platform.sql
-- Phase 1 Connector Control Plane & Bidirectional Sync schema:
--   - Expands shared.platform_connections (types, rate limit, circuit breaker, write-only secret metadata)
--   - Expands shared.cases.ck_cases_source to include 'Internal'
--   - Adds shared.connection_datasets, shared.connector_records
--   - Adds platform.connection_secrets (AES-256-GCM ciphertext + 12B nonce + 16B tag)
--   - Adds platform.connector_test_logs, platform.outbound_sync_jobs
--   - Enforces least-privilege role grants and revokes platform.connection_secrets
--     from role_samsync_api, role_orbit_api, role_bi_ro, role_notify_engine, PUBLIC.
-- Safe to run multiple times (idempotent). Zero cross-schema FKs between samsync.* and orbit.*.
-- =============================================================================

BEGIN;

-- =============================================================================
-- 1. Expand shared.platform_connections
-- =============================================================================

ALTER TABLE shared.platform_connections
    DROP CONSTRAINT IF EXISTS ck_platform_connections_type;

ALTER TABLE shared.platform_connections
    ADD CONSTRAINT ck_platform_connections_type
    CHECK (platform_type IN (
        'SnowAtlas',
        'SnowSLM',
        'Aternity',
        'ServiceNow',
        'MicrosoftGraph',
        'FlexeraOne',
        'CustomRest'
    ));

ALTER TABLE shared.platform_connections
    ADD COLUMN IF NOT EXISTS rate_limit_rpm       int         NOT NULL DEFAULT 60,
    ADD COLUMN IF NOT EXISTS consecutive_failures int         NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS circuit_state        text        NOT NULL DEFAULT 'Closed',
    ADD COLUMN IF NOT EXISTS circuit_opened_at    timestamptz,
    ADD COLUMN IF NOT EXISTS last_error           text,
    ADD COLUMN IF NOT EXISTS has_credentials      boolean     NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS client_id_display    text,
    ADD COLUMN IF NOT EXISTS secret_hint          text,
    ADD COLUMN IF NOT EXISTS metadata_json        jsonb       NOT NULL DEFAULT '{}'::jsonb;

ALTER TABLE shared.platform_connections
    DROP CONSTRAINT IF EXISTS ck_platform_connections_circuit_state;

ALTER TABLE shared.platform_connections
    ADD CONSTRAINT ck_platform_connections_circuit_state
    CHECK (circuit_state IN ('Closed', 'Open', 'HalfOpen'));

-- =============================================================================
-- 1b. Expand shared.cases.ck_cases_source
-- =============================================================================

ALTER TABLE shared.cases
    DROP CONSTRAINT IF EXISTS ck_cases_source;

ALTER TABLE shared.cases
    ADD CONSTRAINT ck_cases_source
    CHECK (case_source IN ('ServiceNow', 'VendorEmail', 'HOT', 'Internal'));

-- =============================================================================
-- 2. shared.connection_datasets
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.connection_datasets (
    id                       uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    connection_id            uuid        NOT NULL REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    dataset_key              text        NOT NULL,
    display_name             text        NOT NULL,
    direction                text        NOT NULL DEFAULT 'Inbound',
    target_schema            text        NOT NULL,
    target_table             text        NOT NULL,
    polling_interval_minutes int         NOT NULL DEFAULT 60,
    is_enabled               boolean     NOT NULL DEFAULT true,
    selected_fields_json     jsonb       NOT NULL DEFAULT '[]'::jsonb,
    filter_config_json       jsonb       NOT NULL DEFAULT '{}'::jsonb,
    last_watermark           text,
    last_polled_at           timestamptz,
    last_poll_status         text,
    last_record_count        int         NOT NULL DEFAULT 0,
    last_error               text,
    created_at               timestamptz NOT NULL DEFAULT now(),
    updated_at               timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_connection_datasets_conn_key UNIQUE (connection_id, dataset_key),
    CONSTRAINT ck_connection_datasets_direction CHECK (direction IN ('Inbound', 'Outbound', 'Bidirectional')),
    CONSTRAINT ck_connection_datasets_interval CHECK (polling_interval_minutes BETWEEN 1 AND 43200)
);

CREATE INDEX IF NOT EXISTS ix_connection_datasets_due
    ON shared.connection_datasets (is_enabled, last_polled_at);

-- =============================================================================
-- 3. shared.connector_records (Staging Layer)
-- =============================================================================

CREATE TABLE IF NOT EXISTS shared.connector_records (
    id                     uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    connection_id          uuid        NOT NULL REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    dataset_id             uuid        REFERENCES shared.connection_datasets(id) ON DELETE SET NULL,
    account_id             uuid        REFERENCES shared.accounts(id) ON DELETE SET NULL,
    platform_type          text        NOT NULL,
    dataset_key            text        NOT NULL,
    external_id            text        NOT NULL,
    payload_sha256         text        NOT NULL,
    payload_json           jsonb       NOT NULL DEFAULT '{}'::jsonb,
    canonical_entity_table text,
    canonical_entity_id    uuid,
    source_updated_at      timestamptz,
    synced_at              timestamptz NOT NULL DEFAULT now(),
    archived_at            timestamptz,
    CONSTRAINT uq_connector_records_key UNIQUE (connection_id, dataset_key, external_id)
);

CREATE INDEX IF NOT EXISTS ix_connector_records_account
    ON shared.connector_records (account_id, platform_type, dataset_key);

CREATE INDEX IF NOT EXISTS ix_connector_records_synced
    ON shared.connector_records (synced_at DESC);

CREATE INDEX IF NOT EXISTS ix_connector_records_payload_gin
    ON shared.connector_records USING gin (payload_json);

-- =============================================================================
-- 4. platform.connection_secrets (Encrypted Dev Vault — Never Plaintext)
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.connection_secrets (
    connection_id      uuid        PRIMARY KEY REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    ciphertext         bytea       NOT NULL,
    nonce              bytea       NOT NULL,
    auth_tag           bytea       NOT NULL,
    encryption_alg     text        NOT NULL DEFAULT 'AES-256-GCM',
    key_version        int         NOT NULL DEFAULT 1,
    updated_by_user_id uuid        REFERENCES shared.users(id),
    created_at         timestamptz NOT NULL DEFAULT now(),
    updated_at         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_connection_secrets_nonce_len CHECK (octet_length(nonce) = 12),
    CONSTRAINT ck_connection_secrets_tag_len CHECK (octet_length(auth_tag) = 16)
);

-- =============================================================================
-- 5. platform.connector_test_logs
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.connector_test_logs (
    id               uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    connection_id    uuid        REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    platform_type    text        NOT NULL,
    test_mode        text        NOT NULL DEFAULT 'Saved',
    status           text        NOT NULL,
    http_status_code int,
    latency_ms       int         NOT NULL DEFAULT 0,
    message          text,
    triggered_by     text,
    tested_at        timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_connector_test_logs_mode CHECK (test_mode IN ('Saved', 'Draft', 'ForceAll', 'Scheduled')),
    CONSTRAINT ck_connector_test_logs_status CHECK (status IN ('Succeeded', 'Failed', 'Blocked'))
);

CREATE INDEX IF NOT EXISTS ix_connector_test_logs_conn_tested
    ON platform.connector_test_logs (connection_id, tested_at DESC);

-- =============================================================================
-- 6. platform.outbound_sync_jobs
-- =============================================================================

CREATE TABLE IF NOT EXISTS platform.outbound_sync_jobs (
    id              uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    connection_id   uuid        NOT NULL REFERENCES shared.platform_connections(id) ON DELETE CASCADE,
    source_app      text        NOT NULL,
    entity_table    text        NOT NULL,
    entity_id       uuid        NOT NULL,
    operation       text        NOT NULL,
    external_id     text,
    idempotency_key text        NOT NULL,
    payload_json    jsonb       NOT NULL DEFAULT '{}'::jsonb,
    status          text        NOT NULL DEFAULT 'Pending',
    retry_count     int         NOT NULL DEFAULT 0,
    max_retries     int         NOT NULL DEFAULT 5,
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    last_error      text,
    response_json   jsonb,
    created_at      timestamptz NOT NULL DEFAULT now(),
    processed_at    timestamptz,
    CONSTRAINT uq_outbound_sync_jobs_idempotency UNIQUE (idempotency_key),
    CONSTRAINT ck_outbound_sync_jobs_source_app CHECK (source_app IN ('samsync', 'orbit', 'admin', 'automation')),
    CONSTRAINT ck_outbound_sync_jobs_operation CHECK (operation IN ('Create', 'Update')),
    CONSTRAINT ck_outbound_sync_jobs_status CHECK (status IN ('Pending', 'Processing', 'Succeeded', 'Failed', 'DeadLetter'))
);

CREATE INDEX IF NOT EXISTS ix_outbound_sync_jobs_poll
    ON platform.outbound_sync_jobs (status, next_attempt_at);

-- =============================================================================
-- 7. Least-Privilege Role Grants & Secret Isolation
-- =============================================================================

-- Ensure role_admin_api exists if script is ever evaluated standalone after 001
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'role_admin_api') THEN
        BEGIN
            CREATE ROLE role_admin_api NOLOGIN;
        -- #514: roles are server-wide, so a parallel run can create it between the check and here
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END;
    END IF;
END
$$;

-- role_admin_api: Control Plane CRUD + credential management + test logs + outbound job retry
GRANT SELECT, INSERT, UPDATE, DELETE
    ON shared.connection_datasets,
       shared.connector_records
    TO role_admin_api;
GRANT SELECT, INSERT, UPDATE, DELETE
    ON platform.connection_secrets
    TO role_admin_api;
GRANT SELECT
    ON platform.connector_test_logs
    TO role_admin_api;
GRANT SELECT, INSERT, UPDATE
    ON platform.outbound_sync_jobs
    TO role_admin_api;

-- role_auto_engine: Runtime connector polling, canonical projection, audit logging, secret reads, outbound execution
GRANT USAGE ON SCHEMA samsync, orbit TO role_auto_engine;
GRANT SELECT, INSERT, UPDATE
    ON shared.connection_datasets,
       shared.connector_records,
       shared.accounts,
       shared.account_identifiers,
       shared.contacts,
       shared.cases,
       shared.platform_connections,
       samsync.master_servers,
       orbit.platform_checks,
       orbit.signals,
       orbit.account_metrics_daily
    TO role_auto_engine;
GRANT INSERT
    ON shared.audit_log
    TO role_auto_engine;
GRANT SELECT
    ON platform.connection_secrets
    TO role_auto_engine;
GRANT SELECT, INSERT
    ON platform.connector_test_logs
    TO role_auto_engine;
GRANT SELECT, INSERT, UPDATE, DELETE
    ON platform.outbound_sync_jobs
    TO role_auto_engine;

-- role_samsync_api & role_orbit_api: Read-only connector staging + outbound job enqueue only (zero secret access)
GRANT SELECT
    ON shared.connection_datasets,
       shared.connector_records
    TO role_samsync_api, role_orbit_api;
GRANT SELECT, INSERT
    ON platform.outbound_sync_jobs
    TO role_samsync_api, role_orbit_api;

-- role_bi_ro: Read-only analytics over connector datasets & staging records (zero secret access)
GRANT SELECT
    ON shared.connection_datasets,
       shared.connector_records
    TO role_bi_ro;

-- Explicit mandatory revocation of platform.connection_secrets from all non-vault roles and PUBLIC
REVOKE ALL ON platform.connection_secrets
    FROM role_samsync_api, role_orbit_api, role_bi_ro, role_notify_engine, PUBLIC;

COMMIT;
