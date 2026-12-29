# CLAUDE.md

Guidance for Claude Code (and other AI agents) working in this repository. Read `README.md` first for the layout.

## Build and test

```bash
dotnet build SamSync.sln -c Release      # backend: 0 warnings expected
dotnet test SamSync.sln -c Release       # all backend tests; run ./scripts/test-env.ps1 first (docs/testing.md) or the real-database ones fail

cd frontend   # or admin-frontend
npm ci
npm run lint    # must have 0 errors (warnings are allowed for now)
npm test        # Vitest + jsdom, tests live next to the code as *.test.ts(x)
npm run build   # tsc --noEmit, then vite build
```

ORBIT has its own solution and build script: `orbit/build.ps1` (Windows only, because of the desktop app). It treats warnings as errors and its Postgres tests need `ORBIT_TEST_PG` (set by `scripts/test-env.ps1`). A test never returns early when what it needs is missing: it fails (see `docs/testing.md`). Follow the rules in `orbit/README.md` when you change anything under `orbit/`.

Before you open a PR, run the checks for the parts you changed. CI (`.github/workflows/samsync-ci.yml`, `orbit-build.yml`) runs the same commands.

## Conventions

- **It's called Sync.** SAMSync became Sync in December 2026. Write Sync in anything people read: pages, messages, emails and documents. Code names, web addresses, headers, saved values and the database keep `samsync`. `CalledSyncTests` fails if the old name comes back.
- **Shared code.** `backend/SamSyncOrbit.*` is used by both Sync and ORBIT. A change there can break either app, so build both.
- **KEEP IN STEP comments** mark logic that is duplicated on purpose. Search for `KEEP IN STEP` and update every copy, for example:
  - password rules in `backend/SamSyncOrbit.SharedData/Auth/PasswordRules.cs`, `frontend/src/auth/passwordRules.ts` and `orbit/src/Orbit.Web/PasswordRules.cs`
  - the sign-in cookie in `SamSync.Api/Auth` and `orbit/src/Orbit.Web/SamSyncLogin.cs`
  - the health score in `orbit/src/Orbit.Core/TechHealth.cs` and `technical-health.js`. It's the only one: Sync shows what ORBIT saved and never works out its own
- **Database.** Make every schema change a new numbered script in `db/` (`NNN_name.sql`) that starts with a `--` comment saying what it does. `db/apply-db.ps1` and the admin console docs pick it up by themselves; a one-off like `014` goes in `$manualScripts` in `apply-db.ps1`. Never edit a script that has already been applied. Schemas are `shared.*`, `samsync.*`, `orbit.*` and `platform.*`. See "Database rules" in `ORBIT_INTEGRATION_GUIDE.md` for naming rules and the `EFCore.NamingConventions` digit pitfall.
- **Authorization** is enforced in the API (policies in `backend/SamSync.Api/Auth`) and never only in the UI. There are six roles: Admin, Lead, Consultant, Support, CJT and ReadOnly.
- **Outbound calls** from connectors go through `OutboundUrlValidator`, and connector secrets go through `IConnectorSecretStore`. Don't bypass either.
- **Every fix or new rule gets a test.** The repo already has adversarial and security tests (`Adversarial*Tests.cs`), so add to them when you touch auth, connectors or document rendering.
- **The frontends** are React 19 function components (Vite 8, TypeScript 7; the backend is .NET 11) with hooks. Keep hooks above any early `return`.

## Safety

- Never commit secrets, real customer names or saved ORBIT data. `orbit-build.yml` fails on `config.json`, `*.env`, `*.pfx`, `atlas-*.xml` and similar files.
- Nothing deploys automatically. Don't run `infra/deploy-*.ps1`, `infra/rollback-dev.ps1` or `db/apply-db.ps1` unless you're asked to, because they change the live Azure dev environment.
- Only `main` publishes `:latest` images. The other branches publish their own tags.
- The developer works on Windows, so give PowerShell commands (`npm.cmd`, `.ps1`) in instructions.
