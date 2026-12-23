# SAMSync 2.0 + ORBIT — Project Handbook & ORBIT Integration Guide

**Repository:** `https://github.com/Owxn-R6/SAMSync-2.0.git`  
**Primary Branch (Live SAMSync Baseline):** `main`  
**Active Integration Branch (Use This Branch):** `SAMSync-Orbit-Combi`  
**Hosting Target:** Azure Container Apps (`cae-samsyncorbit-{env}`, `uksouth`) + Shared Azure Database for PostgreSQL 16 Flexible Server (`samsync_orbit_{env}`) + Shared Azure Blob Storage  
**Last Updated:** 2026-12-10  

---

> [!IMPORTANT]
> **Directives for the ORBIT developer's AI agent — Read First**
>
> 1. **Work ONLY on `SAMSync-Orbit-Combi`** (never commit directly to `main`).
> 2. **Use the new 4-schema shared PostgreSQL database (`samsync_orbit_{env}`):** ORBIT must read and write canonical shared entities in `shared.*` (via `SamSyncOrbit.SharedData` / `PlatformDbContext`) alongside ORBIT's own independent domain tables in `orbit.*` and shared engine tables in `platform.*`. Do **not** store operational data in local JSON/XML files (`config.json`, `engagement.json`, `last-results.json`, `techhealth.json`, DPAPI `.xml`) and do **not** duplicate customer/contact/product/renewal/case tables inside `orbit.*`.
> 3. **Deploy ORBIT into its own dedicated Azure Container App(s):** Provision `ca-orbit-api-${environmentName}` and `ca-orbit-site-${environmentName}` (or a single `ca-orbit-${environmentName}` container if serving static assets from ASP.NET Core) inside the existing ACA Environment `cae-samsyncorbit-${environmentName}`, using the already-provisioned `mi-orbit-api-${environmentName}` Managed Identity and separate GHCR images.
> 4. **Zero Conflict with the Existing SAMSync Azure Build:** Both applications must run **in parallel**. Never rename, modify, scale down, or break `ca-samsync-api-dev`, `ca-samsync-site-dev`, `ca-notify-engine-dev`, `ca-auto-engine-dev`, or `ca-n8n-dev`. Never push `:latest` GHCR tags for SAMSync containers from `SAMSync-Orbit-Combi`. Always run `az deployment group what-if` before deploying Bicep changes.
> 5. **Strict Schema & Security Boundaries:** `orbit.*` and `samsync.*` **never** hold direct Foreign Keys to each other; join only through `shared.*`. Every `shared.*` mutation must record `source_app = 'orbit'` in `shared.audit_log`. Never persist live Microsoft Graph mail/Teams chat payloads in PostgreSQL (GDPR live-read rule). Never commit secrets or real customer/PII data to Git or Dev Essentials.

---

## 1. Executive Summary & Unification Architecture

**SAMSync 2.0** and **ORBIT** are being unified around a **"Two Parallel Independent Sites over a Shared Azure Core"** topology:

- **Parallel Applications & Containers:** SAMSync 2.0 (`ca-samsync-site-*` + `ca-samsync-api-*`) and ORBIT (`ca-orbit-site-*` + `ca-orbit-api-*`) deploy and scale independently inside a single Azure Container Apps (ACA) Environment (`cae-samsyncorbit-{env}`).
- **One Unified PostgreSQL Database (`samsync_orbit_{env}`):** Segmented into **4 logical schemas** (`shared`, `samsync`, `orbit`, `platform`) with least-privilege PostgreSQL roles (`role_samsync_api`, `role_orbit_api`, `role_notify_engine`, `role_auto_engine`, `role_bi_ro`, `role_migrator`). Both apps immediately read and write the **same** canonical `shared.*` customer, contact, platform connection, product, renewal, case, timeline note, and user records while keeping app-specific state isolated in `samsync.*` and `orbit.*`.
- **Shared Platform Engines:** Both apps share `SamSync.Notifications` (`ca-notify-engine-*`, real-time SSE bell + webhook/SMTP) and `SamSync.Automation` (`ca-auto-engine-*`, scheduled/event rules + job watermarks + optional `ca-n8n-*` visual workflows).
- **Shared Storage & Identity:** Both apps share Azure Blob Storage (isolated containers: `samsync-docs`, `samsync-imports`, `orbit-attachments`, `generated-files`) and unified user identity/6-role RBAC (`Admin`, `Lead`, `Consultant`, `Support`, `CJT`, `ReadOnly`).

```mermaid
flowchart TB
    users["Internal Users (Softcat VPN, ALLOWED_CLIENT_IP)"]

    subgraph cae["Shared Azure Container Apps Environment (cae-samsyncorbit-{env})"]
        subgraph parallel_sites["Parallel External Web Sites (HTTPS Ingress)"]
            samsync_site["ca-samsync-site-{env} (React/Vite + Nginx)"]
            orbit_site["ca-orbit-site-{env} (ORBIT Frontend + Nginx)"]
            n8n_site["ca-n8n-{env} (Optional Visual Workflows)"]
        end

        subgraph parallel_apis["Parallel Internal Application APIs (Port 8080)"]
            samsync_api["ca-samsync-api-{env} (.NET 8 Web API, mi-samsync-api)"]
            orbit_api["ca-orbit-api-{env} (ORBIT .NET 8 Web API, mi-orbit-api)"]
        end

        subgraph shared_engines["Shared Internal Platform Engines (Port 8080, X-Internal-Key)"]
            notify_eng["ca-notify-engine-{env} (SSE Bell + Webhook/SMTP, mi-notify-engine)"]
            auto_eng["ca-auto-engine-{env} (Scheduled Rules + Pollers, mi-auto-engine)"]
        end
    end

    subgraph paas["Shared Azure PaaS Core"]
        pg["Azure PostgreSQL 16 Flexible Server (samsync_orbit_{env} | Schemas: shared, samsync, orbit, platform)"]
        blob["Azure Blob Storage (samsync-docs, samsync-imports, orbit-attachments, generated-files)"]
        logs["Log Analytics Workspace (log-samsyncorbit-{env})"]
        ent["Enterprise Promotion Only: Azure Service Bus + Key Vault + ACR + Private Endpoints"]
    end

    users -->|"HTTPS (VPN Allowlist)"| samsync_site
    users -->|"HTTPS (VPN Allowlist)"| orbit_site
    users -->|"HTTPS (VPN Allowlist)"| n8n_site

    samsync_site -->|"/api/* proxy"| samsync_api
    orbit_site -->|"/api/* proxy"| orbit_api

    samsync_api <-->|"SSE /api/notifications/stream + Wake"| notify_eng
    orbit_api <-->|"SSE /api/notifications/stream + Wake"| notify_eng
    samsync_api -->|"Trigger / Rules"| auto_eng
    orbit_api -->|"Trigger / Rules"| auto_eng
    auto_eng -->|"API-First Mutations & Wake"| samsync_api
    auto_eng -->|"API-First Mutations & Wake"| orbit_api
    auto_eng -->|"API-First Wake"| notify_eng

    samsync_api -->|"RW shared + samsync, INS platform.outbox_events"| pg
    orbit_api -->|"RW shared + orbit, INS platform.outbox_events"| pg
    notify_eng -->|"RO shared, RW platform.notifications + outbox"| pg
    auto_eng -->|"RW platform.automation_* + rules/watermarks"| pg

    samsync_api -->|"MI Blob RBAC"| blob
    orbit_api -->|"MI Blob RBAC (orbit-attachments)"| blob
    cae -.-> logs
```

---

## 2. What Has Been Built So Far (Current Repository State)

### 2.1 Repository Layout (`SAMSync 2.0/`)

```text
SAMSync 2.0/
├── SamSync.sln                                  # 4 .NET 8 projects (Api, SharedData, Notifications, Automation)
├── .github/workflows/build-containers.yml       # Builds 4 GHCR images on push to main / manual dispatch
├── backend/
│   ├── SamSyncOrbit.SharedData/                 # Shared EF Core DbContext, Entities, IMessageBus (Outbox)
│   │   ├── PlatformDbContext.cs                 # Maps shared.*, samsync.*, 4 of 9 orbit.*, platform.*
│   │   ├── Entities/SharedEntities.cs
│   │   └── Messaging/IMessageBus.cs             # PostgresOutboxMessageBus
│   ├── SamSync.Api/                             # SAMSync 2.0 REST API (.NET 8)
│   │   ├── Auth/                                # SignedCookieAuthHandler, DevAuthHandler, Roles, Policies, CredentialBootstrapService
│   │   ├── Controllers/                         # Auth, Automation, Notifications, Accounts, Renewals, Consultancy, Tasks, Documents, Servers, Cases, Mappings, Bugs, Features, Users, Pages, Notes, Health
│   │   ├── Data/                                # ISamSyncRepository, PostgresSamSyncRepository, InMemorySamSyncRepository, InMemoryStore
│   │   ├── Models/Entities.cs
│   │   ├── Services/                            # NotifyingOutboxMessageBus, NotifyEngineClient, AutoEngineClient
│   │   ├── Dockerfile                           # Context: backend/ | Exposes 8080 | USER app
│   │   └── Program.cs
│   ├── SamSync.Notifications/                   # Shared Notification Engine (v2.1.0)
│   │   ├── OutboxNotificationWorker.cs          # Polls platform.outbox_events, dedupes, dispatches, wakes SSE
│   │   ├── NotificationChannels.cs              # WebhookNotificationChannel, SmtpNotificationChannel
│   │   ├── Dockerfile                           # Context: backend/ | Exposes 8080 | USER app
│   │   └── Program.cs                           # /health, /api/engine/status, /api/notifications/*, /api/notifications/stream (SSE)
│   └── SamSync.Automation/                      # Shared Automation Engine (v2.1.0)
│       ├── AutomationBootstrap.cs               # Auto-creates platform.automation_rules & seeds 5 built-in rules
│       ├── ScheduledAutomationWorker.cs         # 60s scheduler loop + rule/job execution + notification wake
│       ├── Dockerfile                           # Context: backend/ | Exposes 8080 | USER app
│       └── Program.cs                           # /health, /api/jobs/runs, /api/jobs/trigger/{jobName}, /api/rules/*
├── frontend/                                    # SAMSync 2.0 SPA (React 18.3 + TS 5.7 + Vite 6 + React Router 7)
│   ├── DESIGN.md                                # Softcat Corporate Purple tokens, typography, layout rules
│   ├── PRODUCT.md
│   ├── Dockerfile                               # Multi-stage Node build -> Nginx runtime
│   ├── nginx.conf.template                      # SSE /api/notifications/stream + /api/ proxy to ${API_UPSTREAM_URL}
│   └── src/                                     # 18 lazy routes, Login, CommandPalette, HelpDrawer, NotificationCenter, AutomationEditor, PageStudio
├── db/                                          # PostgreSQL 16 idempotent bootstrap & migrations
│   ├── 001_schemas_and_roles.sql                # pgcrypto, citext, 4 schemas, 6 least-privilege roles
│   ├── 002_init_40_tables.sql                   # 40 core tables + shared.v_contacts_with_hc_flag + indexes + grants
│   ├── 003_seed_dev_data.sql                    # Synthetic dev accounts, users, connections, cases, servers, ORBIT metrics
│   ├── 004_auth_credentials.sql                 # shared.local_credentials + (admins come from Bootstrap:AdminEmails)
│   ├── 005_access_requests.sql                  # shared.access_requests + grants
│   ├── 006_automation_rules.sql                 # platform.automation_rules (also auto-bootstrapped by SamSync.Automation)
│   └── apply-db.ps1                             # Applies 001..005 via psql or az postgres flexible-server execute
└── infra/
    ├── main.bicep                               # Full Azure ACA + Postgres 16 + Blob + Log Analytics (+ Enterprise flags + n8n)
    ├── dev-free.bicepparam                      # $0 Dev Essentials profile (uksouth, scale-to-zero, VPN allowlist, n8n enabled)
    ├── enterprise.bicepparam                    # Prod promotion profile (ACR, Service Bus, Key Vault, Private Endpoints)
    ├── deploy-dev.ps1                           # Interactive Bicep what-if + deploy for dev-free
    ├── deploy-n8n-dev.ps1                       # Targeted n8n deployment/sync script (PS 5.1 safe)
    ├── rollback-dev.ps1                         # Container revision rollback script
    └── README_AZURE_DEV.md
```

### 2.2 Backend Capabilities Already Implemented

- **`SamSyncOrbit.SharedData` (`net10.0`, `Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4`, `EFCore.NamingConventions 10.0.1`):**
  - Exposes `AddSharedPostgres(connectionString)` configuring `PlatformDbContext` with `UseNpgsql(...).UseSnakeCaseNamingConvention()`.
  - Provides `IMessageBus` and `PostgresOutboxMessageBus` (inserts `Pending` rows into `platform.outbox_events`).
- **`SamSync.Api` (Dual-Mode Startup in `Program.cs`):**
  - **PostgreSQL Mode** (when `ConnectionStrings:Default` is set): wires `PlatformDbContext`, `NotifyingOutboxMessageBus`, `PostgresSamSyncRepository`, `CredentialBootstrapService`, and `SignedCookieAuthHandler` (`samsync_session`).
  - **Local Demo Mode** (when `ConnectionStrings:Default` is empty): wires `InMemorySamSyncRepository` and `DevAuthHandler` so frontend/local dev runs with zero database dependencies.
  - **Auth, Security & 6-Role RBAC:**
    - HMAC-SHA256 signed `HttpOnly`, `SameSite=Strict`, `Secure` (on HTTPS) cookie (`samsync_session`) using `AUTH_SIGNING_KEY` (>= 32 chars; each token type is signed with its own key derived from it, and the old form is refused unless `AUTH_ACCEPT_LEGACY_SIGNATURES=true`); 8-hour default lifetime or 30-day Remember Me.
    - Brute-force lockout (5 failed attempts -> 15-minute lockout), forced password change flag (`must_change_password`), forgot-password alert, self-service access requests (`/api/auth/request-access`, admin approve/decline), and audited Admin impersonation (`/api/auth/impersonate/start`, `/stop`, `/impersonation-logs`).
    - 6 canonical roles in `SamSyncOrbit.Auth/Roles.cs`: `Admin`, `Lead`, `Consultant`, `Support`, `CJT`, `ReadOnly`.
    - 9 authorization policies in `AuthorizationPolicies.cs`: `AnyAuthenticated`, `AccountsWrite`, `ConsultancyWrite`, `DocumentsWrite`, `CasesWrite`, `MappingsWrite`, `BugsWrite`, `UsersManage`, `AutomationManage`.
    - First admin accounts come from the `Bootstrap:AdminEmails` setting.
  - **Implemented API Controllers:**
    - `AuthController` (`/api/auth/*`), `AutomationController` (`/api/automation/*`), `NotificationsController` (`/api/notifications/*`), plus `SamSyncControllers.cs`: `HealthController`, `AccountsController`, `RenewalsController`, `ConsultancyController`, `TasksController`, `DocumentsController`, `ServersController`, `CasesController`, `MappingsController`, `BugsController`, `FeaturesController`, `UsersController`, `PagesController`, `NotesController`.
- **`SamSync.Notifications` (v2.1.0):**
  - `OutboxNotificationWorker` polls `platform.outbox_events` (batch 25, 10s interval, or immediate wake via `POST /api/outbox/process`), retries up to 5 times before moving to `DeadLetter`.
  - Deduplicates per recipient using `dedupe_key = outbox-{eventId:N}-{recipientId:N}`.
  - Resolves recipients from `payload_json` (`broadcastAll`, `recipientUserId`, `recipientUserIds`, `recipientRoles`, or fallback to `Admin` + `Lead`).
  - Streams live SSE events via `NotificationBroadcaster` on `GET /api/notifications/stream` (`notification-sync`, `notification-created`, `notification-heartbeat`).
  - Pluggable outbound channels (`WebhookNotificationChannel` via `NOTIFICATION_WEBHOOK_URL`, `SmtpNotificationChannel`) logged into `platform.notifications.delivery_logs_json`.
  - Protected on all non-`/health` endpoints by `X-Internal-Key` matching `INTERNAL_SERVICE_KEY`.
- **`SamSync.Automation` (v2.1.0):**
  - `AutomationBootstrap` idempotently ensures `platform.automation_rules` exists and seeds 5 built-in rules (`renewals.expiry_check`, `consultancy.task_spawner`, `consultancy.project_chaser`, `consultancy.project_closer`, `escalations.check`).
  - `ScheduledAutomationWorker` checks enabled `Schedule` rules every 60 seconds, executes handlers, writes `platform.automation_job_runs` and `platform.sync_watermarks`, emits notifications via `IMessageBus`, and nudges `NOTIFY_ENGINE_URL`.
  - Already routes `orbit.*` job names to `target_app = "orbit"` (`ScheduledAutomationWorker.cs` line 95).
  - Protected on all non-`/health` endpoints by `X-Internal-Key` matching `INTERNAL_SERVICE_KEY`.

### 2.3 Frontend (`frontend/`) & Design System (`frontend/DESIGN.md`)

- **Stack:** React `18.3.1`, TypeScript `5.7.2`, Vite `6.0.6`, `react-router-dom` `7.1.1`, `lucide-react` `0.469.0`.
- **Visual Identity:** Softcat Corporate Purple L-frame (`--sidebar-bg`: `#22103b` dark / `#291347` light, `--topbar-bg`: `#1b0d30` dark / `#24113d` light, `--accent`: `#7a3ff1` dark / `#6628d9` light), Dark Mode default with Light Mode toggle (`samsync_theme_v2` in `localStorage`), `IBM Plex Sans` + `IBM Plex Mono` (`tabular-nums`), E6 Minimal Signal Governance Frame vector logo (`SamSyncLogo.tsx`) + `public/favicon.svg`.
- **Features Live:** 18 lazy-loaded routes (`Home`, `Accounts`, `AccountDetail`, `Consultancy`, `ConsultancyDetail`, `Tasks`, `Documents`, `DocumentDetail`, `Servers`, `Reporting`, `BugsFeatures`, `Cases`, `CaseDetail`, `Mappings`, `Users`, `AutomationEditor`, `PageStudio`, `CustomPageView`), `LoginPage`, `CommandPalette` (`Ctrl+K`), `HelpDrawer`, `NotificationCenter` (SSE bell), `CommentThread`.
- **Nginx Reverse Proxy (`frontend/nginx.conf.template`):** Proxies `/api/notifications/stream` (with `proxy_buffering off`, `proxy_read_timeout 3600s`) and `/api/` to `${API_UPSTREAM_URL}`, with SPA fallback to `/index.html`.

### 2.4 Azure Infrastructure (`infra/`) & CI/CD

- **Dev Essentials Stack (`infra/dev-free.bicepparam` + `infra/main.bicep`):**
  - Resource Group: `rg-samsync-orbit-dev` in `uksouth`
  - ACA Environment: `cae-samsyncorbit-dev` (Consumption workload profile, `minReplicas = 0` scale-to-zero)
  - Existing ACA Apps:
    - `ca-samsync-site-dev` (external ingress port 80, Softcat VPN IP restriction from `ALLOWED_CLIENT_IP`)
    - `ca-samsync-api-dev` (internal ingress port 8080, identity `mi-samsync-api-dev`)
    - `ca-notify-engine-dev` (internal ingress port 8080, identity `mi-notify-engine-dev`)
    - `ca-auto-engine-dev` (internal ingress port 8080, identity `mi-auto-engine-dev`)
    - `ca-n8n-dev` (external ingress port 5678, VPN allowlisted, backed by `n8n_dev` DB, `N8N_PROXY_HOPS = 1`)
  - Shared PostgreSQL 16 Flexible Server: `samsyncorbit-pg-dev-{suffix}`, database `samsync_orbit_dev`, extensions `citext,pgcrypto`.
  - Shared Storage Account: containers `samsync-docs`, `samsync-imports`, `orbit-attachments`, `generated-files`.
- **Pre-Built ORBIT Infrastructure Already in `infra/main.bicep`:**
  - `mi-orbit-api-${environmentName}` (`miOrbitApi`) User-Assigned Managed Identity is **already provisioned**.
  - `orbit-attachments` and `generated-files` Blob containers are **already provisioned**.
  - `Storage Blob Data Contributor` RBAC role assignment (`orbitBlobRole`) for `miOrbitApi` is **already provisioned**.
- **Enterprise Flags (`infra/enterprise.bicepparam`):** `enableAcr`, `enableServiceBus` (`notifications-dispatch`, `automations-trigger`), `enableKeyVault`, `enablePrivateEndpoints`, `Standard_D2ds_v4`, `minReplicas = 1`.
- **CI/CD (`.github/workflows/build-containers.yml`):** Builds and pushes `samsync-api`, `samsync-notifications`, `samsync-automation`, and `samsync-site` to `ghcr.io/owxn-r6/*` on push to `main` or `workflow_dispatch`.

---

## 3. Shared PostgreSQL Database Structure & Unification Blueprint

The PostgreSQL 16 database (`samsync_orbit_{env}`) currently contains **43 tables + 1 view** across 4 logical schemas (`shared`, `orbit`, `samsync`, `platform`):

```mermaid
flowchart LR
    subgraph apps["Application Identities / DB Roles"]
        r_sam["role_samsync_api (SAMSync 2.0 API)"]
        r_orb["role_orbit_api (ORBIT API)"]
        r_not["role_notify_engine (Notification Engine)"]
        r_aut["role_auto_engine (Automation Engine)"]
        r_bi["role_bi_ro (Future BI Views)"]
    end

    subgraph db["PostgreSQL 16: samsync_orbit_{env}"]
        s_shared["shared.* (15 tables + 1 view: accounts, account_identifiers, contacts, platform_connections, products, account_products, account_renewals, renewal_products, cases, timeline_notes, users, local_credentials, access_requests, user_preferences, audit_log)"]
        s_orbit["orbit.* (9 tables: account_settings, configurations, engagement_snapshots, engagement_plans, platform_checks, signals, account_metrics_daily, campaigns, campaign_accounts)"]
        s_samsync["samsync.* (13 tables: lookup_catalog, account_profiles, software_versions, consultancy_projects, consultancy_tasks, documents, document_recommendations, document_section_definitions, master_servers, server_performance_logs, contact_imports, staging_contacts, feedback_items)"]
        s_platform["platform.* (6 tables: outbox_events, notifications, generated_files, automation_job_runs, sync_watermarks, automation_rules)"]
    end

    r_sam -->|"RW"| s_shared
    r_sam -->|"RW"| s_samsync
    r_sam -->|"INS/SEL outbox & files"| s_platform

    r_orb -->|"RW (canonical core)"| s_shared
    r_orb -->|"RW (ORBIT exclusive)"| s_orbit
    r_orb -->|"INS/SEL outbox & files"| s_platform

    r_not -->|"RO"| s_shared
    r_not -->|"RW"| s_platform

    r_aut -->|"RO"| s_shared
    r_aut -->|"RW"| s_platform

    r_bi -->|"RO"| s_shared
    r_bi -->|"RO"| s_samsync
    r_bi -->|"RO"| s_orbit
```

### 3.1 `shared.*` Schema — Canonical Core (Read & Write by Both SAMSync and ORBIT)

All 15 tables + 1 view already exist in PostgreSQL (`db/002_init_40_tables.sql`, `db/004_auth_credentials.sql`, `db/005_access_requests.sql`) and are mapped in `SamSyncOrbit.SharedData/PlatformDbContext.cs`, with `GRANT SELECT, INSERT, UPDATE, DELETE` already granted to `role_orbit_api`.

| Table / View | Purpose | How ORBIT Should Read & Write It |
|---|---|---|
| `shared.accounts` | Canonical customer master (`id`, `name`, `softcat_acct_code`, `servicenow_account_id`, `primary_snow_id`, `account_manager`, `billing_schedule`, `is_lapsed`, `is_active`) | **Primary customer lookup.** Never store customer master records in `orbit.*`. Join all `orbit.*` rows on `account_id = shared.accounts.id`. |
| `shared.account_identifiers` | Typed 1:Many crosswalk (`identifier_type`, `identifier_value`, `external_name`, `site_scope`, `is_primary`, `mapping_status`) | **Replaces `atlas-<slug>` / `spe:<site>:<Customer>` keys.** Resolve Snow Atlas tenants (`snow_atlas_tenant_id`, `snow_atlas_slug`), SLM sites (`snow_slm_customer_id`, `snow_slm_customer_name`), `orbit_legacy_key`, and `servicenow_account_id` here. |
| `shared.contacts` & `shared.v_contacts_with_hc_flag` | Unified customer contacts (`email`, `job_role`, `account_permission`, `snow_portal_username`, `is_lead_contact`, `servicenow_contact_id`) | Read & upsert customer contacts here (replaces ORBIT `config.json` contacts) so SAMSync Healthchecks and ORBIT share one contact list. |
| `shared.platform_connections` | Metadata-only external endpoints (`platform_type`: `SnowAtlas \| SnowSLM \| Aternity \| ServiceNow \| MicrosoftGraph`, `base_url`, `tenant_or_site_key`, `auth_mode`, `key_vault_secret_ref`, `is_spe_shared`, `is_enabled`, `last_tested_at`, `last_test_status`) | **Replaces ORBIT's 51 DPAPI `.xml` files.** Store zero secrets in DB; resolve credentials via `key_vault_secret_ref` (Key Vault in Enterprise / ACA secrets in Dev). |
| `shared.products` & `shared.account_products` | Product catalog & per-account entitlements (`order_ref`, `schedule`, `passed_aggregation_test`, `passed_portal_test`, `testing_note`) | Feeds ORBIT `/api/commercial` & commercial scoring while staying synced with SAMSync Accounts & Healthchecks. |
| `shared.account_renewals` & `shared.renewal_products` | Renewal dates, `license_count`, `is_expired`, `is_notice_served`, `renewal_keys_json` | Feeds ORBIT Renewal Risk & QBRs; SAMSync Automation already runs `renewals.expiry_check` against this table. |
| `shared.cases` | Unified ServiceNow + VendorEmail + HOT cases (`case_source`: `ServiceNow \| VendorEmail \| HOT`, `vendor_name`, `vendor_case_ref`, `email_message_id`, `is_active`) | ORBIT writes Flexera/vendor email cases (`case_source = 'VendorEmail'`, `email_message_id`, `vendor_case_ref`) and reads open ServiceNow/HOT cases per account. |
| `shared.timeline_notes` | Unified polymorphic notes (`entity_type`, `entity_id`, `author_user_id`, `source_app`: `'samsync' \| 'orbit'`, `body`, `attachments_json`) | **Replaces ORBIT `customerNotes` / `/api/customer-notes`.** Always set `source_app = 'orbit'` on notes created in ORBIT; attachments point to Blob container `orbit-attachments`. |
| `shared.users`, `shared.local_credentials`, `shared.access_requests` | Internal Softcat staff directory (`entra_oid`, `email`, `app_role`, `servicenow_user_id`), password hashes, access requests | Shared login & 6-role RBAC across both apps. **Do not create separate ORBIT user tables.** |
| `shared.user_preferences` | 1:1 per-user settings (`is_morning_summary_enabled`, `last_summary_sent_at`, `last_seen_whats_new_version`, `channels_json`, `dashboard_prefs_json`) | Store ORBIT morning summary & dashboard preferences alongside notification channel preferences. |
| `shared.audit_log` | Immutable append-only audit log (`actor_user_id`, `source_app`, `action`, `entity_schema`, `entity_table`, `entity_id`, `diff_json`) | **Mandatory:** Every create/update/delete in ORBIT touching `shared.*` (and key `orbit.*` mutations) must append a row with `source_app = 'orbit'`. |

### 3.2 `orbit.*` Schema — Already Created in PostgreSQL (9 Tables)

All 9 `orbit.*` tables **already exist** in `db/002_init_40_tables.sql` with constraints, indexes, and `GRANT SELECT, INSERT, UPDATE, DELETE ... TO role_orbit_api`:

| # | Table | EF Core Status in `PlatformDbContext.cs` | Replaces ORBIT Legacy Store / Purpose |
|---|---|---|---|
| 1 | `orbit.account_settings` | **Mapped** (`OrbitAccountSetting`) | `config.json` (`muted`, `POST /api/mute`, `POST /api/atlas/lapsed`) — `muted_until`, `mute_reason`, `is_lapsed_archived` |
| 2 | `orbit.platform_checks` | **Mapped** (`OrbitPlatformCheck`) | `last-results.json` + `techhealth.json` detail (`source_platform` `SnowAtlas \| SnowSLM \| Aternity`, `stale_device_count`, `quarantine_count`, `summary_json`, `extender_agents_json`, `detail_json`) |
| 3 | `orbit.signals` | **Mapped** (`OrbitSignal`) | `techhealth.json` signals (`signal_key`, `severity` `Green \| Amber \| Red`, `status`, `title`, `recommended_action`, `payload_json`) |
| 4 | `orbit.account_metrics_daily` | **Mapped** (`OrbitAccountMetricDaily`) | `scan-history.json` + `health-history.json` daily rollups (`metric_date`, `source_platform`, device counts, `tech_health_score`, `engagement_score`, `breakdown_json`) |
| 5 | `orbit.configurations` | **NOT YET mapped in EF Core** | `config.json` global settings + `/api/engagement/config` (`config_key`, `environment_stage`: `'Staging' \| 'Production'`, `is_active`, `value_json`) |
| 6 | `orbit.engagement_snapshots` | **NOT YET mapped in EF Core** | `engagement.json` (`data`, `commercial`, `history`) — `(account_id, snapshot_date)` unique, `engagement_score`, `setup_depth_score`, JSON snapshots |
| 7 | `orbit.engagement_plans` | **NOT YET mapped in EF Core** | `engagement.json` (`plan`, `outcomes`) + `/api/engagement/plan`, `/outcome`, `/plan-case` (`title`, `status`, `generated_case_text`, `plan_items_json`, `outcomes_json`) |
| 8 | `orbit.campaigns` | **NOT YET mapped in EF Core** | ORBIT Campaigns module (`name`, `campaign_type`, `status`, `owner_user_id`, `target_criteria_json`, `started_at`, `ended_at`) |
| 9 | `orbit.campaign_accounts` | **NOT YET mapped in EF Core** | ORBIT Campaigns enrollment join (`campaign_id`, `account_id`, `status`, `notes`) |

> [!NOTE]
> **Action Required by the ORBIT developer's agent:** Create an `OrbitDbContext` inside `backend/Orbit.Api` (or add the 5 missing entities to `SamSyncOrbit.SharedData` if shared with `SamSync.Automation`) so all 9 `orbit.*` tables are mapped cleanly. See Section 4.2 for the `EFCore.NamingConventions` digit-column rule.

### 3.3 `samsync.*` Schema — SAMSync Exclusive (13 Tables)

`lookup_catalog`, `account_profiles`, `software_versions`, `consultancy_projects`, `consultancy_tasks`, `documents`, `document_recommendations`, `document_section_definitions`, `master_servers`, `server_performance_logs`, `contact_imports`, `staging_contacts`, `feedback_items`.  
**Rule:** `role_orbit_api` does **not** have direct access to `samsync.*`. If ORBIT needs SAMSync-owned data (e.g., `samsync.software_versions` for `/api/agents`), call `SAMSync 2.0 API` over internal HTTPS (`SAMSYNC_API_URL`) rather than querying `samsync.*` directly.

### 3.4 `platform.*` Schema — Shared Platform Engines (6 Tables)

- `platform.outbox_events` (`INSERT` + `SELECT` granted to `role_orbit_api`) — ORBIT enqueues notifications (`source_app = 'orbit'`) and async job triggers.
- `platform.notifications` (`SELECT` granted to `role_orbit_api`) — unified inbox served to both UI bells via `ca-notify-engine`.
- `platform.generated_files` (`INSERT` + `SELECT` granted to `role_orbit_api`) — tracks async `OrbitReportPdf`, `QbrPack`, `AtlasUsersZip` exports stored in Blob Storage.
- `platform.automation_job_runs`, `platform.sync_watermarks`, `platform.automation_rules` — managed by `SamSync.Automation` (`target_app = 'orbit'` is already allowed by `ck_automation_rules_target_app`).

### 3.5 Legacy ORBIT Data Stores -> Target Mapping

| Legacy ORBIT Source (`%LOCALAPPDATA%\Programs\ORBIT\`) | New Cloud Target |
|---|---|
| `config.json` (`customerNotes`, contacts) | `shared.accounts`, `shared.account_identifiers`, `shared.contacts`, `shared.timeline_notes` (`source_app = 'orbit'`) |
| `config.json` (`muted`, user prefs, global settings) | `orbit.account_settings`, `shared.user_preferences`, `orbit.configurations`, `shared.platform_connections` |
| `engagement.json` (`data`, `history`, `commercial`, `plan`, `outcomes`, `alerted`) | `orbit.engagement_snapshots`, `orbit.engagement_plans`, `shared.account_renewals`, `platform.notifications` (`dedupe_key`) |
| `last-results.json` (`atlas{}`, `snow{}`) | `orbit.platform_checks` |
| `scan-history.json`, `health-history.json` | `orbit.account_metrics_daily` |
| `techhealth.json` | `orbit.signals` + `orbit.platform_checks.detail_json` |
| `atlas-*.xml` (40), `snow-*.xml` (9), `servicenow-oauth-*.xml` (2) | `shared.platform_connections.key_vault_secret_ref` -> Azure Key Vault (Enterprise) / ACA Secrets (Dev) |
| QBR `.eml`/packs, Atlas user `.zip` exports, ORBIT PDFs | `platform.generated_files` + Azure Blob (`generated-files` / `orbit-attachments`) |
| `orbit-errors.log` | Structured stdout/stderr logging -> Azure Log Analytics (`log-samsyncorbit-{env}`) |
| `Home` Mail & Teams Chats (`GET /api/state`, `POST /api/refresh`) | **Not stored in DB** — live-fetched per signed-in user via Microsoft Graph OBO token |

---

## 4. Mandatory Guardrails, Naming Standards & Known Pitfalls

### 4.1 Golden Schema & Naming Rules

1. **Zero Cross-Schema Foreign Keys Between `samsync.*` and `orbit.*`:** Neither schema may reference the other's tables. Always link via `shared.accounts`, `shared.users`, `shared.platform_connections`, or `shared.account_identifiers`. `shared.*` never holds FKs into `orbit.*` or `samsync.*`.
2. **Naming Alignment:**
   - **PostgreSQL:** `lowercase_snake_case`, plural table nouns without schema repetition (e.g., `orbit.signals`), **zero** `oh_`/`new_` legacy prefixes.
   - **C# / .NET 8:** `PascalCase` properties auto-mapped via `UseSnakeCaseNamingConvention()`.
   - **JSON / TypeScript:** `camelCase` (`ASP.NET Core` default `System.Text.Json` policy).
3. **Canonical Terms:** Use `account_id` (not `customer_id`), `user_id`, `contact_id`, `connection_id`.
4. **Booleans & Suffixes:** Positive booleans only (`is_`, `has_`, `can_`, `passed_`); `timestamptz` ends in `_at` or `_until`; `date` ends in `_date`; counts end in `_count`; `jsonb` ends in `_json`; RAG values strictly `'Green' | 'Amber' | 'Red'`; never create Postgres `CREATE TYPE ... ENUM` (use `text` + `CHECK`).

### 4.2 Critical Pitfall: `EFCore.NamingConventions` Digit Handling (Commit `bdfe433`)

`EFCore.NamingConventions` (`UseSnakeCaseNamingConvention()`) splits on digits unexpectedly (e.g., `SupportCases12m` or `L3EscalationUserId` won't match `support_cases_12m` / `l3_escalation_user_id`).  
**Rule:** Whenever an EF Core entity property contains a digit, always specify `.HasColumnName("exact_snake_case_name")` explicitly in `OnModelCreating` (see `PlatformDbContext.cs` lines 163 and 186).

### 4.3 Migration Isolation & Expand-and-Contract

- If ORBIT uses EF Core migrations, configure a dedicated history table: `orbit.__ef_migrations_history`.
- If ORBIT adds SQL migrations, create idempotent numbered scripts in `db/` starting at `db/007_orbit_*.sql` (and add them to `db/apply-db.ps1` alongside `006_automation_rules.sql`).
- **Never rename or drop a `shared.*` column in one step** — use Expand (add nullable/default column) -> Backfill -> Contract (drop old column only after both SAMSync and ORBIT stop reading it).

### 4.4 Branch, Container Tag & Dev Security Rules

- **Never overwrite `:latest` from `SAMSync-Orbit-Combi`:** Until `SAMSync-Orbit-Combi` is merged to `main`, `.github/workflows/build-containers.yml` must tag integration builds with branch-scoped tags (e.g. `orbit-combi` and `sha-<short>`) so live `main` containers (`samsync-api:latest`, `samsync-site:latest`, etc.) are never disrupted.
- **Dev Data Hygiene:** Keep synthetic/demo data in `rg-samsync-orbit-dev` until promoted to Softcat's Enterprise subscription (`enterprise.bicepparam`).
- **VPN Restriction:** Any external-facing ORBIT Container App (`ca-orbit-site-{env}`) must apply the same `ipSecurityRestrictions` (`allowedClientIp`) pattern used on `ca-samsync-site-{env}` and `ca-n8n-{env}`.
- **Windows PowerShell 5.1:** Use `npm.cmd` (not `npm`) in PowerShell if execution policy blocks `.ps1` wrappers, and keep deploy scripts compatible with Windows PowerShell 5.1.

---

## 5. Step-by-Step Integration Playbook for the ORBIT developer's AI agent

### Step 1 — Checkout `SAMSync-Orbit-Combi` & Inspect Baseline

```powershell
git clone https://github.com/Owxn-R6/SAMSync-2.0.git
cd SAMSync-2.0
git fetch origin
git checkout -B SAMSync-Orbit-Combi origin/SAMSync-Orbit-Combi
```

Read these baseline files before writing code:
- `SamSync.sln`
- `backend/SamSyncOrbit.SharedData/PlatformDbContext.cs` & `Entities/SharedEntities.cs`
- `backend/SamSync.Api/Program.cs`, `Auth/SignedCookieAuthHandler.cs` (cookie format in `SamSyncOrbit.Auth/SessionCookie.cs`), `Controllers/NotificationsController.cs`, `Services/NotifyingOutboxMessageBus.cs`
- `backend/SamSync.Automation/AutomationBootstrap.cs` & `ScheduledAutomationWorker.cs`
- `db/001_schemas_and_roles.sql`, `db/002_init_40_tables.sql`, `db/006_automation_rules.sql`
- `infra/main.bicep` & `infra/dev-free.bicepparam`

### Step 2 — Create `backend/Orbit.Api` (.NET 8 Web API)

1. Scaffold `backend/Orbit.Api/Orbit.Api.csproj` targeting `net10.0` with `<ProjectReference Include="..\SamSyncOrbit.SharedData\SamSyncOrbit.SharedData.csproj" />` and add it to `SamSync.sln`:
   ```powershell
   dotnet sln SamSync.sln add backend/Orbit.Api/Orbit.Api.csproj
   ```
2. Add `OrbitDbContext` inside `backend/Orbit.Api/Data/OrbitDbContext.cs` (configured with `.UseNpgsql(pgConnection).UseSnakeCaseNamingConvention()`) mapping the **5 remaining `orbit.*` tables** (`orbit.configurations`, `orbit.engagement_snapshots`, `orbit.engagement_plans`, `orbit.campaigns`, `orbit.campaign_accounts`) while registering `AddSharedPostgres(pgConnection)` for `PlatformDbContext` (`shared.*`, `platform.*`, and the 4 already-mapped `orbit.*` tables). *(Alternatively, if `SamSync.Automation` also needs direct EF access to `orbit.engagement_snapshots` / `configurations`, add those 5 entities to `SamSyncOrbit.SharedData/PlatformDbContext.cs`.)*
3. Support the exact same dual-mode startup pattern as `SamSync.Api/Program.cs`:
   - If `ConnectionStrings:Default` is configured -> live PostgreSQL + `SignedCookieAuthHandler` + `NotifyingOutboxMessageBus`.
   - If empty -> local demo / in-memory fallback + `DevAuthHandler`.
4. Add `GET /api/health` returning DB connectivity status and service metadata.
5. Create `backend/Orbit.Api/Dockerfile` mirroring `backend/SamSync.Api/Dockerfile` (build context is `backend/`, exposes port `8080`, `ASPNETCORE_URLS=http://+:8080`, non-root `USER app`).

### Step 3 — Wire Shared & Independent Database Operations

1. **Accounts & Crosswalks:** Resolve Snow Atlas slugs/tenant IDs and SLM customer IDs via `shared.account_identifiers` -> `shared.accounts`. Create/update `shared.accounts` and `shared.account_identifiers` when onboarding or mapping new tenants.
2. **Contacts, Products, Renewals, Cases & Notes:** Read and write directly to `shared.contacts`, `shared.platform_connections`, `shared.account_products`, `shared.account_renewals`, `shared.cases` (`case_source = 'VendorEmail'` for Flexera email ingestion), and `shared.timeline_notes` (`source_app = 'orbit'`).
3. **ORBIT Domain Data:** Read and write all engagement scores, plans, outcomes, platform check snapshots, health signals, daily metrics, account mute/lapsed settings, configs, and campaigns strictly to `orbit.*`.
4. **Audit Trail:** On every write to `shared.*` (and key `orbit.*` mutations), insert into `shared.audit_log` with `source_app = "orbit"`, `actor_user_id`, `action`, `entity_schema`, `entity_table`, `entity_id`, and `diff_json`.

### Step 4 — Wire Unified Auth, 6-Role RBAC & Internal S2S Auth

1. **Session Cookie Compatibility:** Reuse the `SignedCookieAuthHandler` scheme (`CookieName = "samsync_session"`, `AUTH_SIGNING_KEY`, `shared.users`, `shared.local_credentials`) so both apps recognize the same Softcat users and 6 roles (`Admin`, `Lead`, `Consultant`, `Support`, `CJT`, `ReadOnly`).
2. **Service-to-Service Auth:** Include `X-Internal-Key` header (`INTERNAL_SERVICE_KEY`) on outbound calls to `NOTIFY_ENGINE_URL` and `AUTO_ENGINE_URL`, and validate `X-Internal-Key` on any internal endpoints that `SamSync.Automation` calls on `Orbit.Api`.
3. **Enterprise Target:** Both APIs are designed to swap cookie auth to **Microsoft Entra ID OIDC SSO + Managed Identity App-Role JWTs** when promoted to the corporate subscription.

### Step 5 — Integrate Shared Notification Engine (`SamSync.Notifications`)

1. Publish notifications via `IMessageBus` / `NotifyingOutboxMessageBus` (`sourceApp = "orbit"`, `eventType = "orbit.<domain>.<past_verb>"`, e.g. `"orbit.health.signal_raised"`).
2. Conform `PayloadJson` to what `OutboxNotificationWorker.cs` expects:
   ```json
   {
     "title": "Stale Devices Alert — Contoso Ltd",
     "message": "42 stale devices detected on Snow Atlas tenant.",
     "deepLinkUrl": "/accounts/00000000-0000-0000-0000-000000000000",
     "recipientRoles": ["Admin", "Lead", "Support"],
     "channels": ["in_app", "webhook"]
   }
   ```
   *(Supported targeting keys: `broadcastAll`, `recipientUserId`, `recipientUserIds`, `recipientRoles`.)*
3. Wake scale-to-zero `ca-notify-engine` with `POST {NOTIFY_ENGINE_URL}/api/outbox/process` (`X-Internal-Key`).
4. Expose `/api/notifications/*` and proxy `GET /api/notifications/stream` to `${NOTIFY_ENGINE_URL}/api/notifications/stream?userId=...` (see `SamSync.Api/Controllers/NotificationsController.cs` + `Services/NotifyEngineClient.cs`).

### Step 6 — Integrate Shared Automation Engine (`SamSync.Automation`) & Async Artifacts

1. **Scheduled Pollers:** Port ORBIT's scheduled collectors (`Atlas.cs` 40 tenants, `Snow.cs` 9 sites, `Aternity.cs`, Flexera email ingestion, daily `orbit.account_metrics_daily` rollups) into `SamSync.Automation` (or invoke `Orbit.Api` internal endpoints from `ScheduledAutomationWorker`) using `orbit.*` job keys:
   - e.g., `orbit.atlas.poll`, `orbit.slm.poll`, `orbit.aternity.poll`, `orbit.metrics.daily_rollup`, `orbit.engagement.score_refresh`.
   - Seed rules in `AutomationBootstrap.cs` with `TargetApp = "orbit"` so they appear and can be toggled/run in SAMSync's Automation Editor UI (`/automation`).
2. **On-Demand Triggers:** For ORBIT routes like `/api/atlas/check` or `/api/snow/check`, call `POST {AUTO_ENGINE_URL}/api/jobs/trigger/{jobName}` (with `X-Internal-Key`) or enqueue an outbox event.
3. **Async Exports / QBRs / PDFs:** Track background exports in `platform.generated_files` (`source_app = 'orbit'`, `artifact_type IN ('OrbitReportPdf', 'QbrPack', 'AtlasUsersZip')`) and store files in Azure Blob Storage (`generated-files` or `orbit-attachments`) using `mi-orbit-api-{env}` (`Storage Blob Data Contributor` is already assigned).

### Step 7 — Add `orbit-frontend/` (Parallel Web Site)

1. Place ORBIT's web UI in `orbit-frontend/` at repo root (`SAMSync 2.0/orbit-frontend/`).
2. Add `orbit-frontend/nginx.conf.template` mirroring `frontend/nginx.conf.template`:
   - `/api/notifications/stream` -> `${API_UPSTREAM_URL}` (`proxy_buffering off`, `proxy_read_timeout 3600s`)
   - `/api/` -> `${API_UPSTREAM_URL}`
   - `/` -> `try_files $uri $uri/ /index.html;`
3. Add `orbit-frontend/Dockerfile` building static assets and serving via Nginx on port `8080`.
4. Align styling with `frontend/DESIGN.md` (Softcat Corporate Purple `#22103b`/`#291347` shell, `#7a3ff1`/`#6628d9` accent, `IBM Plex Sans` + `IBM Plex Mono`, Dark Mode default) and connect a Notification Bell component to `/api/notifications/stream`.

### Step 8 — Provision Parallel ORBIT Container Apps in `infra/main.bicep` (Zero Conflict with SAMSync)

Update `infra/main.bicep` cleanly **without altering any existing SAMSync resources**:

1. **Add parameters** (safe defaults so existing `deploy-dev.ps1` runs keep working):
   ```bicep
   @description('Feature flag: deploy parallel ORBIT API and Site Container Apps')
   param enableOrbit bool = false

   @description('Container image for ORBIT API')
   param orbitApiImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'

   @description('Container image for ORBIT Site')
   param orbitSiteImage string = 'mcr.microsoft.com/azuredocs/containerapps-helloworld:latest'
   ```
2. **Add `ca-orbit-api-${environmentName}`** (`if (enableOrbit)`):
   - `managedEnvironmentId: acaEnv.id`, `workloadProfileName: 'Consumption'`
   - `identity.type: 'UserAssigned'`, `userAssignedIdentities: { '${miOrbitApi.id}': {} }` *(already exists in `main.bicep`!)*
   - `ingress`: `external: false`, `targetPort: 8080`, `transport: 'auto'`
   - `registries`: same optional `ghcrUsername`/`ghcrPassword` block as `notifyEngineApp`
   - `secrets`: `pg-conn` (pointing to `samsync_orbit_${environmentName}`), optional `auth-signing-key`, `internal-service-key`, `ghcr-pat`
   - `env`: `ASPNETCORE_URLS=http://+:8080`, `ASPNETCORE_ENVIRONMENT`, `STORAGE_ACCOUNT_URL`, `NOTIFY_ENGINE_URL`, `AUTO_ENGINE_URL`, `SAMSYNC_API_URL=https://${samsyncApiApp.properties.configuration.ingress.fqdn}`, `ConnectionStrings__Default` (`secretRef: 'pg-conn'`), `AUTH_SIGNING_KEY`, `INTERNAL_SERVICE_KEY`
   - `scale`: `minReplicas: minReplicas`, `maxReplicas: environmentName == 'dev' ? 1 : 3`
3. **Add `ca-orbit-site-${environmentName}`** (`if (enableOrbit)`):
   - `ingress`: `external: true`, `targetPort: 8080`, `transport: 'auto'`, same `ipSecurityRestrictions` (`allowedClientIp` Softcat VPN allowlist) as `samsyncSiteApp`
   - `env`: `API_UPSTREAM_URL=https://ca-orbit-api-${environmentName}.internal.${acaEnv.properties.defaultDomain}` *(or `orbitApiApp.properties.configuration.ingress.fqdn`)*
   - `scale`: `minReplicas: minReplicas`, `maxReplicas: environmentName == 'dev' ? 1 : 3`
4. **Wire `ORBIT_API_URL` into `autoEngineApp`** (when `enableOrbit` is true) so `SamSync.Automation` can call ORBIT's API.
5. **Add outputs:** `orbitSiteUrl` and `orbitApiInternalFqdn`.
6. **Verify zero conflict before deploying:**
   ```powershell
   .\infra\deploy-dev.ps1 -WhatIfOnly
   ```
   Confirm `what-if` shows **Create** only for `ca-orbit-api-dev` / `ca-orbit-site-dev` (and at most `Modify` on `ca-auto-engine-dev` env vars), with **zero Delete/Recreate** on `ca-samsync-api-dev`, `ca-samsync-site-dev`, `ca-notify-engine-dev`, `ca-n8n-dev`, Postgres, or Storage.

### Step 9 — Update `.github/workflows/build-containers.yml` Safely

1. Add `orbit-api` (`context: backend`, `dockerfile: backend/Orbit.Api/Dockerfile`) and `orbit-site` (`context: orbit-frontend`, `dockerfile: orbit-frontend/Dockerfile`) to the build matrix.
2. **Protect `main` images:** Update the `on.push.branches` / `tags` logic so pushes to `SAMSync-Orbit-Combi` tag images as `orbit-combi` and `sha-<short>` — **never** `latest` (only `main` pushes should publish `latest`).

### Step 10 — Local Build, Database & Integration Verification Checklist

```powershell
# 1. Build entire .NET 8 solution (SamSync.Api + Orbit.Api + SharedData + Notifications + Automation)
dotnet build SamSync.sln -c Release

# 2. Build both frontends
cd frontend; npm.cmd ci; npm.cmd run build; cd ..
cd orbit-frontend; npm.cmd ci; npm.cmd run build; cd ..

# 3. Apply any new DB scripts (006+ if added) against Dev Postgres
.\db\apply-db.ps1 -PostgresServerName "<your-postgres-server-name>"

# 4. Preview Bicep changes before deploying parallel ORBIT containers
.\infra\deploy-dev.ps1 -WhatIfOnly
```

Before opening a Pull Request from `SAMSync-Orbit-Combi` -> `main`, verify:
- [ ] `ca-samsync-site-dev`, `ca-samsync-api-dev`, `ca-notify-engine-dev`, `ca-auto-engine-dev`, and `ca-n8n-dev` continue functioning with zero regressions.
- [ ] Accounts, contacts, notes, and cases created in ORBIT appear in SAMSync 2.0 (and vice versa) via `shared.*`.
- [ ] `shared.audit_log` records `source_app = 'orbit'` for ORBIT mutations.
- [ ] ORBIT notifications appear in the unified Notification Bell with valid `deepLinkUrl`.
- [ ] Zero secrets or DPAPI `.xml` files exist in the repository or PostgreSQL.

---

## 6. Quick Reference Appendices

### 6.1 Container Environment Variables Matrix

| Variable | `ca-samsync-api` | `ca-orbit-api` (New) | `ca-notify-engine` | `ca-auto-engine` | `ca-samsync-site` / `ca-orbit-site` |
|---|---|---|---|---|---|
| `ConnectionStrings__Default` | `pg-conn` secret | `pg-conn` secret | `pg-conn` secret | `pg-conn` secret | — |
| `AUTH_SIGNING_KEY` | `auth-signing-key` (>=32 chars) | `auth-signing-key` (same key) | — | — | — |
| `INTERNAL_SERVICE_KEY` | `internal-service-key` | `internal-service-key` | `internal-service-key` | `internal-service-key` | — |
| `STORAGE_ACCOUNT_URL` | Blob endpoint (`miSamsyncApi`) | Blob endpoint (`miOrbitApi`) | — | — | — |
| `NOTIFY_ENGINE_URL` | `ca-notify-engine` FQDN | `ca-notify-engine` FQDN | — | `ca-notify-engine` FQDN | — |
| `AUTO_ENGINE_URL` | `ca-auto-engine` internal FQDN | `ca-auto-engine` internal FQDN | — | — | — |
| `SAMSYNC_API_URL` | — | `ca-samsync-api` FQDN | — | `ca-samsync-api` FQDN | — |
| `ORBIT_API_URL` | Optional | — | — | `ca-orbit-api` FQDN | — |
| `API_UPSTREAM_URL` | — | — | — | — | `https://<respective-api-fqdn>` |
| `NOTIFICATION_WEBHOOK_URL` | — | — | Deprecated: use the Admin console connection. Optional Teams/Slack webhook | — | — |

### 6.2 Existing Shared Endpoints Available to ORBIT

| Service | Method & Path | Auth | Purpose |
|---|---|---|---|
| `SamSync.Notifications` | `GET /health`, `GET /api/engine/status` | `/health` open; others `X-Internal-Key` | Engine & outbox health / queue counts |
| `SamSync.Notifications` | `GET /api/notifications`, `GET /api/notifications/summary` | `X-Internal-Key` | Query unified inbox & unread count by `userId` |
| `SamSync.Notifications` | `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all` | `X-Internal-Key` | Mark notifications read |
| `SamSync.Notifications` | `GET /api/notifications/stream?userId={guid}` | `X-Internal-Key` | Live SSE stream (`notification-sync`, `notification-created`, `notification-heartbeat`) |
| `SamSync.Notifications` | `POST /api/outbox/process`, `POST /api/outbox/{id}/retry` | `X-Internal-Key` | Wake outbox worker / retry dead-lettered event |
| `SamSync.Notifications` | `POST /api/notifications/send` | `X-Internal-Key` | Broadcast / role / direct notification push |
| `SamSync.Automation` | `GET /health`, `GET /api/jobs/runs` | `/health` open; others `X-Internal-Key` | View recent job runs & sync watermarks |
| `SamSync.Automation` | `POST /api/jobs/trigger/{jobName}` | `X-Internal-Key` | On-demand job execution (`orbit.*` supported) |
| `SamSync.Automation` | `GET/POST/PUT/DELETE /api/rules`, `POST /api/rules/{id}/toggle`, `/run` | `X-Internal-Key` | Manage scheduled/event rules in `platform.automation_rules` |
| `SamSync.Api` | `GET/POST/PUT /api/accounts`, `/api/renewals`, `/api/cases`, `/api/notes`, `/api/users` | Session cookie + RBAC | Canonical SAMSync REST endpoints if calling API-to-API |
