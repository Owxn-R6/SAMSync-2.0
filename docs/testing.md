# Running the tests

Every test either checks something or fails. None passes because something it needs is missing: if a database or a browser isn't there, the test fails and says how to provide it.

## What the tests need

| Setting | Used by | What it is |
|---|---|---|
| `SAMSYNC_TEST_PG` | `backend/*Tests` (the real-PostgreSQL tests in SamSync.Api.Tests, Admin.Api.Tests and SamSync.Automation.Tests) | Connection string for a throwaway PostgreSQL 16 server with `citext` and `pgcrypto`. Each test makes its own database with a random name and drops it afterwards |
| `ORBIT_TEST_PG` | `orbit/tests/Orbit.Tests` (run by `orbit/build.ps1`) | The same kind of server |
| `FLEXERA_TEST_CHROMIUM` | `backend/SamSync.FlexeraCases.Tests` (the collectors' browser tests, against a fake site on this PC) | Path to a Chrome or Edge executable |

`orbit/build.ps1` also needs Microsoft Edge (to check the page) and Node.js (to test the page code), and stops if either is missing.

Never point these at a shared or live database.

## One command to get them

From the repository root, in PowerShell:

```powershell
./scripts/test-env.ps1
```

It starts a throwaway PostgreSQL 16 on port 5433 (with Docker, using the `postgres:16` image CI uses; without Docker, from a local PostgreSQL install in `$env:PGBIN` or on the PATH), checks it has `citext` and `pgcrypto`, finds Chrome or Edge, and sets all three settings in that PowerShell window. It prints them too, for other shells. The server only listens on this PC, needs no password, and its data is thrown away. Stop it with `./scripts/test-env.ps1 -Stop`.

To run more than one at once (for example two clones testing side by side), give each its own port: `./scripts/test-env.ps1 -Port 5478`. Each port has its own container or data folder (`%TEMP%\samsync-test-pg-<port>`), so they don't collide. Stop it with the same port: `./scripts/test-env.ps1 -Stop -Port 5478`. `scripts/test-test-env.ps1` checks that two ports stay apart and that stopping one leaves the other running.

Then run everything:

```powershell
dotnet test SamSync.sln
./orbit/build.ps1
Push-Location frontend; npm.cmd ci; npm.cmd run lint; npm.cmd test; npm.cmd run build; Pop-Location
Push-Location admin-frontend; npm.cmd ci; npm.cmd run lint; npm.cmd test; npm.cmd run build; Pop-Location
```

The two frontends' Vitest suites need nothing extra.

## In CI

`samsync-ci.yml` gives the backend job a `postgres:16` service and sets `SAMSYNC_TEST_PG` and `FLEXERA_TEST_CHROMIUM` (the runner's Chrome). `orbit-build.yml` starts a throwaway PostgreSQL on the Windows runner and sets `ORBIT_TEST_PG`, plus `SAMSYNC_TEST_PG` for the sign-in lockout test it runs there. No job filters tests out.

## Adding a test that needs one of these

Use `TestEnvironment.Postgres` or `TestEnvironment.Chromium` (`backend/TestSupport/TestEnvironment.cs`, linked into each test project that needs it). Read it inside the test, not in a static field, so tests that don't need it still run. Never return early when it's missing.
