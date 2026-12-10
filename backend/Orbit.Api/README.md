# ORBIT on the SAMSync platform: first slice

ORBIT (the SAM Technical team's dashboard) runs here as two Container Apps next to SAMSync, following
`ORBIT_INTEGRATION_GUIDE.md`:

| Part | Where | Container App |
|---|---|---|
| API (.NET 8) | `backend/Orbit.Api` | `ca-orbit-api-{env}` (internal, port 8080, `mi-orbit-api-{env}`) |
| Web UI | `orbit-frontend/` | `ca-orbit-site-{env}` (external, port 80, VPN allow-list) |
| Tests | `backend/Orbit.Api.Tests` | run by `.github/workflows/orbit-build.yml` |
| Sample customers | `db/007_orbit_seed_demo.sql` | Dev database only |

## What is in

- **Every ORBIT screen** (Home, Customers, Work, Intelligence, Present, Settings), ported as-is from the PowerShell build's
  `web\` folder. It calls the same `/api/*` routes, so `app.js` / `newlayout.js` need no changes beyond the sign-in redirect.
- **Sample data only.** Read routes are served from `DemoData/*.json`: responses captured from ORBIT's own demo mode,
  with every customer fictional (Contoso, Fabrikam, Northwind ...). A test fails the build if a name outside that list appears.
  Dates move forward with time, so "38 minutes ago" stays true.
- **Edits are saved**, with the same rules and wording as `Dashboard.ps1`: customer notes, mutes ("contacted, no response"
  included), QBR dates and actions, Intelligence analysts, Atlas archive/keep/restore, engagement plan and outcomes,
  engagement weights (Admin), suggestions and changes, and screen settings.
  - Database mode: `orbit.configurations` (`orbit.<name>`), `orbit.engagement_plans`, and mutes/archives mirrored to
    `orbit.account_settings`. Every change writes `shared.audit_log` with `source_app = 'orbit'`.
    Customers are found through `shared.account_identifiers` (`orbit_legacy_key`, e.g. `atlas:contoso-pharma`).
  - Local demo mode (no connection string): kept in memory, and everyone is a demo user (role `ORBIT_DEMO_ROLE`, default Admin).
- **All 9 `orbit.*` tables mapped:** 4 in `PlatformDbContext` (already there), 5 in `Data/OrbitDbContext.cs`
  (`configurations`, `engagement_snapshots`, `engagement_plans`, `campaigns`, `campaign_accounts`).
- **Sign-in:** same `shared.users` / `shared.local_credentials` and the same signed `samsync_session` cookie as SAMSync
  (`AUTH_SIGNING_KEY` is shared). 5 failed tries lock for 15 minutes. `orbit-frontend/public/login.html` is the page.
- **Roles:** reads need any signed-in user. Edits need any role but ReadOnly. Engagement weights, Atlas archive and
  exports are Admin only. POSTs must carry `X-Dashboard: 1`, as in the PowerShell build.
- **No secrets anywhere:** settings saves keep screen preferences only. Connection fields, passwords and client secrets
  sent from the Connections screen are dropped, never stored or logged.

## What is stubbed (next slices)

| Area | Now | Next |
|---|---|---|
| Snow Atlas, Snow License Manager, Aternity | Sample data. Check/Test/Discover/Permissions reply "not connected yet" | Port `Orbit.Connectors.*`. Secrets from Key Vault via `mi-orbit-api` (`shared.platform_connections.key_vault_secret_ref`) |
| ServiceNow (cases, raise a case, case months, plan case) | "ServiceNow isn't connected" | Integration user + on-behalf-of (doc 06, row 7) |
| Microsoft 365 (mail, Teams, meetings, suggestion emails) | Sample inbox. Suggestions saved, not emailed | Graph on-behalf-of, `Mail.Send` from the SAMSync shared app |
| Licence position read, weekly sweep, user export, PDF route | Reply "not connected yet" | `SamSync.Automation` jobs (`orbit.*`) + `platform.generated_files` + Blob |
| Connections screen edits | Ignored (Admin screen still shows the sample list) | `shared.platform_connections` + Key Vault writes |
| Notifications bell | Not wired | `IMessageBus` outbox + `/api/notifications/stream` proxy |
| Least-privilege DB login | Uses the same admin `pg-conn` as the other apps in Dev | A login for `role_orbit_api` |

Desktop-only features (share with team, secrets backup/restore) answer `410 Gone`, as agreed in doc 06 "Not ported".

## Run it

No database needed:

```powershell
dotnet run --project backend/Orbit.Api
```

Then serve `orbit-frontend/public` behind anything that proxies `/api/` to it (the container's nginx does this).

## Deploy (Dev)

1. Push: `orbit-build.yml` builds the solution, runs the tests, checks the Bicep, and publishes
   `ghcr.io/<owner>/orbit-api` and `orbit-site` (`:orbit-combi` / branch name + `:sha-<short>`; `:latest` only from `main`).
2. Seed the sample customers: `db/007_orbit_seed_demo.sql` (now in `db/apply-db.ps1`).
3. What-if with ORBIT switched on, and check that it only **creates** `ca-orbit-api-dev` / `ca-orbit-site-dev`
   (plus `ORBIT_API_URL` on `ca-auto-engine-dev`). With `enableOrbit=false` (the default) nothing changes:
   ```powershell
   az deployment group what-if -g rg-samsync-orbit-dev -f infra/main.bicep -p infra/dev-free.bicepparam -p enableOrbit=true orbitApiImage=ghcr.io/owxn-r6/orbit-api:orbit-combi orbitSiteImage=ghcr.io/owxn-r6/orbit-site:orbit-combi
   ```
