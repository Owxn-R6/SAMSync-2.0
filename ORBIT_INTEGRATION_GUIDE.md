# ORBIT next to SAMSync

How ORBIT sits on SAMSync's database. For building and running ORBIT see `orbit/README.md`; for Azure see `orbit/AZURE.md`.

## What runs where

- **ORBIT** is `orbit/src/Orbit.Web`: its pages and service in one container, `ca-orbit-api-{env}`, reached only inside Azure. `ca-orbit-site-{env}` (`orbit-frontend/`) is the front door and opens only on the VPN.
- **SAMSync** (`ca-samsync-api-{env}`, `ca-samsync-site-{env}`), the **admin console** (`ca-admin-{env}`) and the **engines** (`ca-notify-engine-{env}`, `ca-auto-engine-{env}`, `ca-pdf-renderer-{env}`) share the same Container Apps environment and the same PostgreSQL database.
- People, roles and platform connections are managed in the admin console. ORBIT signs people in with their SAMSync email and password (`shared.users`, `shared.local_credentials`) and has no people list, connection forms or keys of its own.

## Who owns which data

The database has four schemas: `shared`, `samsync`, `orbit` and `platform`. ORBIT connects as `role_orbit_api`.

| Data | Owner | How ORBIT uses it |
|---|---|---|
| Customers, contacts, products, renewals, identifiers (`shared.accounts`, `shared.contacts`, `shared.account_products`, `shared.account_renewals`, `shared.account_identifiers`) | SAMSync | Reads them every 5 minutes (`SamSyncCustomers.cs`). A customer added in ORBIT, and its account manager and people, are saved straight into `shared.accounts`, `samsync.account_profiles` and `samsync.consultancy_projects` (`PostgresWork.cs`, `db/056`). ORBIT keeps no copy (`db/058`). |
| Cases (`shared.cases`) | SAMSync | Reads them. Cases ORBIT raises go through `platform.record_orbit_servicenow_request` (`db/051`, now `db/069`). Whether it may raise them by itself is in `platform.servicenow_auto_raise` (`db/069`), which only the Admin console writes. |
| People in pickers (account manager, analyst, consultant and so on) | SAMSync | From `shared.users`, `samsync.account_profiles`, `samsync.lookup_catalog` and `samsync.consultancy_projects` (read access from `db/018`). |
| Source health | Admin console | Reads `shared.platform_connections` and `shared.connection_datasets`: counts and times only, never names, addresses, keys or errors (`SourceHealth.cs`). |
| Which platforms a customer is on | SAMSync and the admin console | Their products and identifiers in SAMSync, plus each connection made for that customer in `shared.platform_connections` (`SamSyncCustomers.cs`): only the account and platform type. A shared connection names no customer, so it adds nobody. ORBIT can't take a platform off while its connection is there (`PostgresWork.cs`). |
| Snow Atlas readings (`orbit.platform_checks`) | Connector platform | Writes them; ORBIT reads and scores them (`StoredReadings.cs`). |
| ORBIT's own: `orbit.account_settings`, `orbit.signals`, `orbit.account_metrics_daily`, `orbit.intel_service`, and the views `orbit.account_indicators` and `orbit.account_score_history` | ORBIT | Keyed by `shared.accounts.id`, so a rename in SAMSync loses nothing (`db/060`). |
| ORBIT's other saved work | ORBIT | One row of `orbit.configurations` called `orbit.workspace`. `db/060` is moving its per-customer parts into the tables above. |
| Audit log (`shared.audit_log`) | Shared | Every change in ORBIT is logged with `source_app = 'orbit'`. If it can't be logged, it isn't saved. |

The old `Orbit.Api` tables are gone: `orbit.read_snapshots` (`db/050`), and `orbit.engagement_snapshots`, `orbit.engagement_plans`, `orbit.campaigns` and `orbit.campaign_accounts` (`db/059`).

## Database rules

These apply to every schema change, for SAMSync and ORBIT alike. Changes are new numbered scripts in `db/` (see `CLAUDE.md`).

### Naming

1. **No foreign keys between `samsync.*` and `orbit.*`.** Link through `shared.accounts`, `shared.users`, `shared.platform_connections` or `shared.account_identifiers`. `shared.*` never references `orbit.*` or `samsync.*`.
2. **Case:** PostgreSQL is `lowercase_snake_case` with plural table nouns that don't repeat the schema (`orbit.signals`) and no `oh_` or `new_` prefixes. C# is `PascalCase`, mapped by `UseSnakeCaseNamingConvention()`. JSON and TypeScript are `camelCase`.
3. **Terms:** `account_id` (not `customer_id`), `user_id`, `contact_id`, `connection_id`.
4. **Types and suffixes:** positive booleans only (`is_`, `has_`, `can_`, `passed_`); `timestamptz` ends in `_at` or `_until`; `date` in `_date`; counts in `_count`; `jsonb` in `_json`. RAG values are `'Green' | 'Amber' | 'Red'`. Never `CREATE TYPE ... ENUM`: use `text` with a `CHECK`.

### The `EFCore.NamingConventions` digit pitfall

`UseSnakeCaseNamingConvention()` splits on digits in ways you won't expect: `SupportCases12m` and `L3EscalationUserId` don't map to `support_cases_12m` and `l3_escalation_user_id`. When a property name contains a digit, always set `.HasColumnName("exact_name")` in `OnModelCreating`, as `PlatformDbContext.cs` does.

### Changing a `shared.*` column

Never rename or drop a `shared.*` column in one step, because SAMSync, ORBIT and the admin console all read them. Add the new column, backfill it, and drop the old one only after nothing reads it.
