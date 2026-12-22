# Browser smoke tests

Signs in to SAMSync and the Admin console in headless Chromium and opens the main pages. A test fails on a console
error, a page crash or a failed `/api` call. CI runs them on every pull request (`.github/workflows/e2e.yml`).

To run them yourself you need an empty PostgreSQL database on your own machine with `demo` in its name. The default is
`postgres://postgres:ci-only@localhost:5432/samsync_e2e_demo`; set `E2E_DATABASE_URL` for another. From the repo root:

```powershell
dotnet build backend/SamSync.Api -c Release
dotnet build backend/Admin.Api -c Release
foreach ($app in 'frontend', 'admin-frontend') { Push-Location $app; npm.cmd ci; npm.cmd run build; Pop-Location }
cd tests/e2e
npm.cmd ci
npx.cmd playwright install chromium
npm.cmd run seed   # schema, made-up data and a test Admin with a random password
npm.cmd test
```

Ports 5000, 5055, 5173 and 5175 must be free. Screenshots of failures are in `test-results/`.
