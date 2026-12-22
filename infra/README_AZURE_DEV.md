# SAMSync 2.0 + ORBIT — $0.00 Azure Dev Environment Runbook

This guide provisions the **$0.00 Azure Dev Essentials** foundation in `uksouth` using **Azure Container Apps (Consumption, scale-to-zero)**, **Azure Database for PostgreSQL Flexible Server (`Standard_B1ms`)**, **Azure Blob Storage (`Standard_LRS`)**, and **GitHub Container Registry (`ghcr.io`)**.

> **Important:** Stick to synthetic/demo data in your Dev Essentials subscription until migrating to your corporate Enterprise subscription (`enterprise.bicepparam`).

---

## Deploying (`infra/deploy.ps1`)

One script for dev, test and prod. `infra/main.bicep` plus `infra/env/<environment>.bicepparam` describe an environment; `infra/env/environments.psd1` says which resource group it is. Sign in with `az login`, then:

```powershell
.\infra\deploy.ps1 -Environment dev -ImageTag sha-1234567                          # preview: changes nothing
.\infra\deploy.ps1 -Environment dev -ImageTag sha-1234567 -ApplyDatabase -Apply    # release
.\infra\deploy.ps1 -Environment dev -ImageTag sha-1234567 -Infrastructure          # also preview Bicep changes
```

- A normal release only changes images: every app and job is pinned to the commit. Settings and secrets are untouched.
- `-Infrastructure` applies the Bicep too. It reads secrets and hand-set values from the running apps (or `-KeyVaultName`) and never generates any. It stops if the what-if would remove a setting, secret, registry or IP rule; put it in the Bicep or parameter file, or pass `-AllowRemove`.
- The database is dry-run on live and demo first. New scripts run only with `-ApplyDatabase` (it connects from your machine, so your address must be allowed on the server).
- Smoke checks: SAMSync and Admin `/` and `/api/health` give 200, ORBIT `/` gives 302, and each new revision is ready.
- Rollback: run the command the script prints (the previous images). The database is not rolled back.
- A new environment: confirm its names in `environments.psd1`, create the resource group, set the secrets as `$env:` variables (the script names any that are missing), then run with `-Infrastructure`.
- Before the first `-Infrastructure -Apply` on dev, read the what-if line by line: the dev parameter file has not yet been compared with the live environment.
- Not in Bicep yet: the Azure OpenAI account (`add-ai-summaries-dev.ps1`).

The other `deploy-*`, `add-*-job` and `rollback-dev` scripts are deprecated. The steps below are the old first-time setup, kept for reference.

---

## Step 1: Install Azure CLI & Sign In

```powershell
winget install Microsoft.AzureCLI
```

Close and reopen PowerShell, then sign in and confirm your Dev Essentials subscription is active:

```powershell
az login
az account show
```

*(Tip: Set a £15 / \$20 Cost Management budget alert in the Azure Portal on day 1.)*

---

## Step 2: Deploy the $0 Azure Foundation (`infra/deploy-dev.ps1`)

The VPN range that the apps are locked to is not kept in the repo. Set it once before you run any `deploy-*.ps1` script (adding it to your PowerShell profile saves doing it every time). The scripts stop if it's missing, so they never deploy an app that is open to the internet:

```powershell
$env:ALLOWED_CLIENT_IP = '<corporate VPN IP>/32'
```

From `SAMSync 2.0\`:

```powershell
.\infra\deploy-dev.ps1 -RunDeprecated
```

What this does:
1. Detects your current public IP for a temporary Dev PostgreSQL firewall rule.
2. Prompts securely for a PostgreSQL admin password.
3. Runs `az deployment group what-if` so you can preview every resource before creation.
4. Deploys `main.bicep` with `dev-free.bicepparam` (`enableAcr = false`, `enableServiceBus = false`, `enableKeyVault = false`, `enablePrivateEndpoints = false`, `minReplicas = 0`).

---

## Step 3: Bootstrap the 40-Table Shared PostgreSQL Database (`db/apply-db.ps1`)

Using the `Postgres Host` printed at the end of Step 2:

```powershell
.\db\apply-db.ps1 -PostgresServerName "<your-postgres-server-name>"
```

This applies:
- `001_schemas_and_roles.sql` — creates `shared`, `samsync`, `orbit`, `platform` + 6 roles
- `002_init_40_tables.sql` — creates all **40 tables + 1 view** (`shared.v_contacts_with_hc_flag`)
- `003_seed_dev_data.sql` — loads synthetic dev accounts, users, connections, cases, servers, and ORBIT metrics

---

## Step 4: Build Images in GitHub Actions (`ghcr.io`) & Update ACA

1. Push the `SAMSync 2.0\` folder to a GitHub repository and wait for `.github/workflows/build-containers.yml` to publish `samsync-api:latest` and `samsync-site:latest` to `ghcr.io/<your-github-username>/`.
   *(Ensure package visibility allows ACA pull, or configure a GHCR PAT secret on the ACA apps if the repo/packages are private.)*
2. Update `infra/dev-free.bicepparam` (`samsyncApiImage` & `samsyncSiteImage`) to point to your `ghcr.io` images and re-run `.\infra\deploy-dev.ps1`.

---

## Alerts

`monitoring.bicep` adds alerts for app restarts and 5xx responses, Postgres CPU, storage and failed connections, and the log daily cap at 80%. Set `$env:ALERT_EMAIL` before `deploy-dev.ps1` to have them emailed; without it they only show in the portal. To add them to an existing environment without redeploying the apps (this watches the four SAMSync apps; pass `appNames` to watch others):

```powershell
az deployment group create -g <resource-group> --template-file infra/monitoring.bicep `
  --parameters logAnalyticsName=<workspace> postgresServerName=<server> alertEmail=<address>
```

---

## Keeping the apps warm during working hours

On the Consumption plan every app scales to zero when nobody uses it, so the first visit of the day waits for a cold start. The user-facing apps (`ca-samsync-api-dev`, `ca-samsync-site-dev`, `ca-orbit-api-dev`, `ca-orbit-site-dev`, `ca-admin-dev`) have a cron scale rule that holds one replica from 7am to 7pm UK time, Monday to Friday. Outside that window they still scale to zero, and a request still wakes them.

- **Bicep:** `keepWarmDuringWorkHours = true` in `dev-free.bicepparam`. Change the window with `workHoursStart`, `workHoursEnd` and `workHoursTimeZone`.
- **Live apps, no full redeploy:** run `.\infra\set-work-hours-dev.ps1`. It only changes the scale rules (each app gets a new revision). Use `-Start '0 7 * * *' -End '0 19 * * *'` to include weekends, or `-Off` to go back to scale to zero all day.

A replica held up by the cron rule is billed at the active rate. One 0.25 vCPU / 0.5 GiB app warm for 12 hours on weekdays is roughly 240,000 vCPU-seconds and 475,000 GiB-seconds a month, before the monthly free grant of 180,000 vCPU-seconds and 360,000 GiB-seconds per subscription. The PDF renderer (1 vCPU / 2 GiB) and the background workers stay scale to zero.

---

## First admin accounts

No names are kept in the repo. SAMSync's API gives a temporary password (`AUTH_BOOTSTRAP_PASSWORD`, to be changed at first sign-in) to each address in `Bootstrap:AdminEmails`, and creates an Admin account for an address that doesn't exist yet. Accounts that already have a password are left alone. With the setting empty, nothing happens.

```powershell
az containerapp update -g <resource group> -n ca-samsync-api-dev --set-env-vars "Bootstrap__AdminEmails=first@example.com,second@example.com"
```
