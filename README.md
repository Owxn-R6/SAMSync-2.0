# Sync + ORBIT

One repository for two internal web apps that share a PostgreSQL database and are hosted in Azure:

- **Sync** replaces the `new_SAMSync` Power Platform app. It was called SAMSync until December 2026, and its code, web addresses and database still are. It covers accounts, cases, projects, renewals and documents for the SAM teams.
- **ORBIT** covers customer health, cases and projects across the SAM teams. It has a Windows desktop version and an Azure web version. See [`orbit/README.md`](orbit/README.md).

Sync covers accounts with ORBIT's health score and Sync's own warning signs, a Mine / Team home page, renewals, HOT customers, cases with analytics, consultancy projects and tasks, documents with review and versions, an activity log and customer timeline, and data quality checks. It works on phones and tablets. The Admin console manages users, API clients, connections, automation, pages, documents, the audit log and the in-app documentation (**Docs**), which has the change list, roles and permissions, architecture and runbooks.

## What's here

| Folder | What it is |
|---|---|
| `frontend/` | Sync web app (React 19, TypeScript, Vite). Falls back to built-in sample data when the API isn't running |
| `admin-frontend/` | Admin console pages (React, Vite). Built into the `Admin.Api` image |
| `backend/SamSync.Api` | Sync REST API (ASP.NET Core) with six roles: Admin, Lead, Consultant, Support, CJT, ReadOnly |
| `backend/Admin.Api` | Admin console API: users and access requests, API clients, connections, automation rules, pages, audit log and Document Studio |
| `backend/SamSync.Automation` | Background worker for scheduled automation rules and connector syncs |
| `backend/SamSync.Notifications` | Background worker that sends notifications from the outbox |
| `backend/SamSyncOrbit.SharedData` | EF Core contexts (`SharedDbContext`, `PlatformDbContext`, `SamSyncDbContext`) and password rules, shared by Sync and ORBIT |
| `backend/SamSyncOrbit.Connectors` | Connectors for ServiceNow, Snow SLM, Aternity and generic OAuth2 REST, with secret storage and outbound URL checks |
| `backend/SamSyncOrbit.SnowAtlas` | Snow Atlas health connector for the automation engine. It compiles ORBIT's own `Orbit.Core` Snow Atlas and health score files, so a change to those files affects both apps |
| `backend/SamSync.FlexeraCases` | Scheduled job that brings in Flexera Community cases and release notes |
| `backend/SamSyncOrbit.Documents` | Document generator: block schema, HTML rendering, sanitising, PDF through Gotenberg, Azure Blob storage |
| `backend/*.Tests` | xUnit tests for each of the projects above |
| `orbit/`, `orbit-frontend/` | ORBIT (its own solution, `orbit/Orbit.slnx`) and the nginx front door for its Azure version |
| `db/` | Numbered PostgreSQL scripts (`NNN_name.sql`) and `apply-db.ps1` |
| `infra/` | Azure Bicep (`main.bicep`) and the dev deploy and rollback scripts |
| `.github/workflows/` | CI and container builds (see below) |

Further reading: [`ORBIT_INTEGRATION_GUIDE.md`](ORBIT_INTEGRATION_GUIDE.md) for who owns which data and the database naming rules, [`infra/README_AZURE_DEV.md`](infra/README_AZURE_DEV.md) for the Azure dev runbook, [`db/CONNECTOR_TABLE_MAPPING.md`](db/CONNECTOR_TABLE_MAPPING.md), and [`frontend/DESIGN.md`](frontend/DESIGN.md) and [`frontend/PRODUCT.md`](frontend/PRODUCT.md) for the design system and product notes.

## Running locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Node.js 22.19 or later.

```powershell
# Sync API on http://localhost:5000
dotnet run --project backend/SamSync.Api

# Sync web app on http://localhost:5173 (proxies /api to :5000)
cd frontend
npm.cmd install
npm.cmd run dev

# Admin console API on http://localhost:5055 and its pages on http://localhost:5175
dotnet run --project backend/Admin.Api
cd admin-frontend; npm.cmd install; npm.cmd run dev
```

If the API isn't running, the Sync web app switches to **Local Demo Mode** and uses sample data. Without a database, `SamSync.Api` uses header-based dev sign-in. Both APIs only start that way in Development (set by their `launchSettings.json`) and refuse to start anywhere else, including Azure. Swagger is available when `ENABLE_SWAGGER=true`.

On Windows, use `npm.cmd` if PowerShell blocks `npm.ps1`.

## Tests and checks

```powershell
./scripts/test-env.ps1              # a throwaway PostgreSQL and a browser for the tests that need them (see docs/testing.md)
dotnet test SamSync.sln            # all backend tests: the real-database ones fail without the line above

cd frontend                        # the same commands work in admin-frontend
npm.cmd run lint
npm.cmd test
npm.cmd run build
```

To build and test ORBIT, run `orbit/build.ps1` on Windows. See [`orbit/README.md`](orbit/README.md).

## Database

`db/apply-db.ps1 -PostgresServerName <server> -ResourceGroupName <group>` applies the numbered scripts in order (all but `014`) to the Azure dev database. Add `-Demo` to apply them to the separate demo database too. It records which scripts have run and skips them next time; `-DryRun` shows what would happen and `-Force` runs recorded scripts again. Before the first run on an existing database, read the note on `-Baseline` in the Admin console docs: it marks every script as run without running any. Script `014` is a one-off that you run by hand, as explained at the top of the file. To add a script, create `db/NNN_name.sql` with the next free number and start it with a `--` comment saying what it does: the first paragraph of that comment is its entry in the Admin console docs. `apply-db.ps1` and the docs find it by themselves (a script to be run only by hand goes in `$manualScripts` in `apply-db.ps1`). The admin console's tests fail on a missing header or a number used twice.

## CI and deployment

- **`samsync-ci.yml`** runs on every pull request. It runs the .NET build and tests, lint, tests and build for both frontends, and a Bicep lint and build of `infra/`.
- **`build-containers.yml`** runs on a schedule (08:00, 12:00 and 16:00 UTC) or by hand, not on each push, so a merge is published at the next slot. It runs the checks above, then pushes the Sync images (`samsync-api`, `-notifications`, `-automation`, `-site`, `-admin`) to GHCR.
- **`security-scan.yml`** runs CodeQL and Trivy scans.
- **`image-scan.yml`** builds every image on every pull request, fails on a root user or a fixable HIGH/CRITICAL vulnerability, and keeps each image's SBOM.
- All of these are required checks on main, admins included: see [`docs/ci-gates.md`](docs/ci-gates.md) for the list and the branch and environment rules.
- **`e2e.yml`** runs browser smoke tests of Sync and the Admin console on every pull request. See [`tests/e2e/README.md`](tests/e2e/README.md).
- **`orbit-build.yml`** builds and tests ORBIT and scans for files that must never be committed on every pull request, and publishes `orbit-api` and `orbit-site` on the same schedule as `build-containers.yml`.
- Nothing deploys automatically. Deploy in this order: new database scripts (live, then demo), any new settings (`AUTH_SIGNING_KEY`, 32 or more characters, is required), then the new images. A new database also needs `Bootstrap__AdminEmails` on the Sync API to create its first admins.
- To go live, someone runs `infra/deploy.ps1 -Environment dev -ImageTag sha-<commit>`. It previews only; add `-ApplyDatabase -Apply` to release. It prints the rollback command. See [`infra/README_AZURE_DEV.md`](infra/README_AZURE_DEV.md).
