# Connector -> Dataset -> Canonical PostgreSQL Table & Column Mapping

**Scope:** Verified schema audit across `db/001_schemas_and_roles.sql` through `db/012_connector_platform.sql` (58 tables + 1 view across `shared.*`, `samsync.*`, `orbit.*`, and `platform.*`).

---

## 1. Architectural & Boundary Invariants

1. **Zero Cross-Schema Foreign Keys (`samsync.*` <-> `orbit.*`):**
   - `samsync.*` (18 tables) references only `shared.*`, `samsync.*`, and `platform.generated_files`.
   - `orbit.*` (10 tables) references only `shared.*` and `orbit.*`.
   - `shared.*` (21 tables + 1 view) references only `shared.*`.
   - `platform.*` (9 tables) references only `shared.*`.
   - All cross-application correlation joins strictly through `shared.*` (`shared.accounts`, `shared.account_identifiers`, `shared.platform_connections`, `shared.users`, `shared.cases`, `shared.connector_records`).
2. **Zero Graph Mail / Teams Chat Persistence:**
   - `MicrosoftGraph` (`users_presence`) is `LiveReadOnly`. Live Microsoft Graph mail and Teams chat payloads are **never** persisted to `shared.connector_records`, `orbit.*`, `samsync.*`, or `platform.*`.
3. **Secret Isolation (`platform.connection_secrets`):**
   - Plaintext credentials are never stored in `shared.platform_connections`, `shared.audit_log`, `platform.connector_test_logs`, `platform.outbound_sync_jobs`, or `shared.connector_records`.
   - `platform.connection_secrets` stores AES-256-GCM ciphertext (`ciphertext`, 12-byte `nonce`, 16-byte `auth_tag`) for Dev and is explicitly **revoked** from `role_samsync_api`, `role_orbit_api`, `role_bi_ro`, `role_notify_engine`, and `PUBLIC`. Only `role_admin_api` (write/delete) and `role_auto_engine` (runtime read) hold grants.
4. **Immutable Audit Trail (`shared.audit_log`):**
   - Every create, update, toggle, delete, credential write/delete, circuit reset, or connector-driven canonical mutation on `shared.*` appends an immutable row to `shared.audit_log` (`source_app IN ('samsync', 'orbit', 'admin', 'automation', 'notification')`).

---

## 2. Connector -> Dataset -> Staging -> Canonical Table & Column Mapping

All inbound/bidirectional connectors first stage raw payloads into `shared.connector_records` keyed by `(connection_id, dataset_key, external_id)` with `payload_sha256` change detection. `ConnectorUpsertPipeline` projects canonical rows when `payload_sha256` changes.

| Platform Type | Dataset Key | Direction | Staging Table | Canonical Target Table(s) | Key Column Mapping (`Source Field` -> `PostgreSQL Column`) | Natural / Upsert Key |
|---|---|---|---|---|---|---|
| `ServiceNow` | `accounts` | `Inbound` | `shared.connector_records` | `shared.accounts`, `shared.account_identifiers` | `sys_id` -> `accounts.servicenow_account_id` & `account_identifiers.identifier_value` (`identifier_type = 'servicenow_account_id'`); `number` -> `identifier_value` (`identifier_type = 'servicenow_acct_number'`); `name` -> `accounts.name` / `external_name`; `u_account_manager` -> `accounts.account_manager` | `(identifier_type, identifier_value)` |
| `ServiceNow` | `contacts` | `Inbound` | `shared.connector_records` | `shared.contacts` | `sys_id` -> `servicenow_contact_id`; `name` -> `full_name`; `email` -> `email`; `title` -> `job_role`; `account` -> resolved `account_id` via `shared.account_identifiers` | `servicenow_contact_id` (within resolved `account_id`) |
| `ServiceNow` | `cases` | `Bidirectional` | `shared.connector_records` | `shared.cases` *(outbound via `platform.outbound_sync_jobs`)* | `sys_id` -> `servicenow_case_id`; `number` -> `case_number`; `account` -> `account_id`; `contact` -> `contact_id`; `assigned_to` -> `assigned_user_id` (via `shared.users.servicenow_user_id`); `priority` -> `priority`; `state` -> `state`; `active` -> `is_active`; `assignment_group` -> `assignment_group`; `short_description` -> `short_description`; `description` -> `description`; `close_notes` -> `close_notes`; `opened_at` -> `opened_at`; `resolved_at` -> `resolved_at`; `closed_at` -> `closed_at`; `opened_by` -> `servicenow_opened_by_id`; `case_source = 'ServiceNow'` | `servicenow_case_id` / `case_number` |
| `SnowAtlas` | `technical_health` | `Inbound` | `shared.connector_records` | `shared.account_identifiers`, `orbit.platform_checks`, `shared.licence_positions` | One reading per tenant per read (Snow Atlas computers, Extenders, connectors, agent versions), stored as read for ORBIT to score: `tenant` -> `identifier_value` (`snow_atlas_tenant_id`); whole reading -> `detail_json`; raw counts (total, reporting, old90, newestScan, errors) -> `summary_json`; `old90` -> `stale_device_count`; Extenders -> `extender_agents_json`; `status` always `Unknown`; licences per `vendor` and the compliance summary -> one `shared.licence_positions` row per publisher per day (db/128). Nothing is scored, trended or raised here | `(account_id, checked_at, source_platform)` |
| `SnowSLM` | `customers` | `Inbound` | `shared.connector_records` | `shared.account_identifiers`, `samsync.master_servers` | `customerId` -> `identifier_value` (`snow_slm_customer_id`); `customerName` -> `identifier_value` (`snow_slm_customer_name`, `site_scope = connection.tenant_or_site_key`); `serverName` / `appVersion` -> `samsync.master_servers` | `(identifier_type, identifier_value)` / `server_name` |
| `SnowSLM` | `technical_health` | `Inbound` | `shared.connector_records` | `shared.account_identifiers`, `orbit.platform_checks`, `orbit.account_metrics_daily`, `shared.licence_positions` | Modernised SLM 9 / SPE reading (computers, scans, users, applications, licences, agent versions), stored as read for ORBIT to score: `customerId` -> `identifier_value` (`snow_slm_customer_id`); whole reading -> `detail_json`; raw counts -> `summary_json`; `old90` -> `stale_device_count`; `quarantined` -> `quarantine_count`; `status` always `Unknown`; optional licences -> `shared.licence_positions` | `(account_id, checked_at, source_platform = 'SnowSLM')` |
| `SnowSLM` | `health_metrics` | `Inbound` | `shared.connector_records` | `orbit.platform_checks`, `orbit.account_metrics_daily`, `orbit.signals` | Legacy dataset shape: `totalDevices` -> `total_device_count`; `activeDevices` -> `active_device_count`; `staleDevices` -> `stale_device_count`; `quarantineCount` -> `quarantine_count`; `dujStatus` / `details` -> `detail_json` | `(account_id, metric_date, source_platform = 'SnowSLM')` |
| `Aternity` | `device_health` | `Inbound` | `shared.connector_records` | `orbit.platform_checks`, `orbit.account_metrics_daily`, `orbit.signals` | `totalDevices` -> `total_device_count`; `activeDevices` -> `active_device_count`; `staleDevices` -> `stale_device_count`; `signals` -> `orbit.signals` | `(account_id, metric_date, source_platform = 'Aternity')` |
| `FlexeraOne` | `inventory_summary` | `Inbound` | `shared.connector_records` | `shared.account_identifiers`, `orbit.account_metrics_daily` | `orgId` -> `identifier_value` (`flexera_customer_id`); `deviceCount` -> `total_device_count`; `activeCount` -> `active_device_count`; `summary` -> `breakdown_json` *(note: `orbit.platform_checks.ck_platform_checks_source` constrains `source_platform` to `SnowAtlas | SnowSLM | Aternity`, so FlexeraOne metrics project to `orbit.account_metrics_daily` + `shared.connector_records`)* | `(account_id, metric_date, source_platform)` |
| `FlexeraDocs` | `release_notes` | `Inbound` (push-only) | `shared.connector_records` | `shared.vendor_release_notes` | Not polled: docs.flexera.com's firewall refuses plain HTTP clients. Pages are added with Send to Sync. `url`, `productSlug`, `productName`, `pageSlug`, `title`, `contentText`, `contentHtml` (not sanitised; dropped for pages over 240 KB), `contentSha256` (of the full text). `last_checked_at` moves on every read, `last_changed_at` only when the hash changes | `url` |
| `FlexeraCommunity` | `cases` | `Inbound` (push-only) | `shared.connector_records` | `shared.cases` | Not polled. The Flexera case job (`backend/SamSync.FlexeraCases`, Container Apps Job every 30 minutes) signs in to community.flexera.com with a headless browser, reads the case list's own JSON (`/s/sfsites/aura`) and POSTs it to the engine (`/api/flexera-job/cases` with its own `FLEXERA_JOB_KEY`, which also gives it the connection's sign-in; `/api/connectors/ingest` while the key is not set). `caseNumber` -> `vendor_case_ref` (and `case_number` when free); `subject` -> `short_description`; `description` -> `description`; `status` -> `state`; `isClosed` (or a closed status) -> `is_active`; `priority`/`severity` -> `priority`; `createdDate` -> `opened_at`; `closedDate` -> `closed_at`; `case_source = 'Flexera'`, `vendor_name = 'Flexera'`; account = the connection's account, if set | `(case_source = 'Flexera', vendor_case_ref)` |
| `CustomRest` | `records` | `Inbound` | `shared.connector_records` | `shared.connector_records` (staging-only; read via `GET /api/connector-data`) | Arbitrary JSON payload stored in `payload_json`, indexed by `external_id` and `account_id` | `(connection_id, dataset_key, external_id)` |
| `MicrosoftGraph` | `users_presence` | `LiveReadOnly` | **N/A** | **None** (ephemeral live read only; zero DB persistence) | N/A | N/A |

---

## 3. Canonical Constraint & FK Safety Rules

- **Unmapped Account Handling:** `shared.contacts.account_id`, `orbit.platform_checks.account_id`, `orbit.signals.account_id`, and `orbit.account_metrics_daily.account_id` are `NOT NULL` FKs to `shared.accounts(id)`. When no account resolves via `connection.account_id` or `shared.account_identifiers`, keep the record staged in `shared.connector_records` with `account_id = NULL` and `canonical_entity_id = NULL`, skipping canonical projection until mapped.
- **ServiceNow Outbound `Create` Write-Back:** When `POST /api/now/table/sn_customerservice_case` succeeds, write `sys_id` (`servicenow_case_id`) and `number` (`case_number` when blank) back to `shared.cases`, and set `external_id = sys_id` on `platform.outbound_sync_jobs`.
- **`ck_cases_source` Expansion (`db/012_connector_platform.sql`):** Expanded `shared.cases.ck_cases_source` from `('ServiceNow', 'VendorEmail', 'HOT')` to `('ServiceNow', 'VendorEmail', 'HOT', 'Internal')` so internally raised cases from `Orbit.Api` / `SamSync.Api` can persist and enqueue outbound ServiceNow sync jobs cleanly.
- **EF Core Digit-Boundary Mapping Rule:** every context (`SharedDbContext`, `PlatformDbContext`, `SamSyncDbContext`) uses `.UseSnakeCaseNamingConvention()`. Every EF property containing digits **must** declare `.HasColumnName(...)` explicitly:
  - `SamAccountProfile.L3EscalationUserId` -> `l3_escalation_user_id`
  - `SamDocumentEntity.SupportCases12m` -> `support_cases_12m`
  - `SharedConnectorRecord.PayloadSha256` -> `payload_sha256`
