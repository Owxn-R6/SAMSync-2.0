# ORBIT in Azure, next to SAMSync

**Made-up data only** until Softcat's security sign-off. ORBIT connects to no platform itself: connections are set up in the admin console.

## How it fits

| Container app | What's in it |
|---|---|
| `ca-orbit-api-dev` | ORBIT itself: the pages and the service (`orbit/`). Can't be reached from outside Azure |
| `ca-orbit-site-dev` | The front door (`orbit-frontend/`). Passes every request to the one above. Only opens on Softcat's VPN |

These are the same two the old ORBIT used, so the address hasn't changed. The old one is in GitHub's history.

- **Sign-in:** ORBIT's own sign-in page, with the same email and password as SAMSync.
- **People:** managed in the admin console, for SAMSync and ORBIT together. ORBIT has no list of its own here, and its menu has no People & access or Sources (customers come from SAMSync). Changes in the console work in ORBIT straight away.

| In the admin console | In ORBIT |
|---|---|
| Admin | ORBIT admin: everyday work, plus customers and Sources |
| Lead, Consultant, Support, CJT | Everyday work |
| ReadOnly | Can look at everything and change nothing |
| Team | Their home team: SAM Technical, SAM Intelligence, Delivery, Aternity DEX, Customer Journey or FinOps. Anything else counts as no team. Everybody can look at every team's pages |

- **Log:** everything people change in ORBIT goes in `shared.audit_log`, marked `orbit`, so the console's audit page shows it. If it can't be logged, it isn't saved.
- **Saving:** in SAMSync's PostgreSQL, in one row of `orbit.configurations` called `orbit.workspace`. ORBIT doesn't change the database's layout.
- **Customers, contacts and cases** are only SAMSync's (issue #24). ORBIT keeps no copy: a customer added in ORBIT, the account manager, the Intelligence service and contact, the CJT contact and the aligned consultant are saved straight into `shared.accounts`, `samsync.account_profiles` and `samsync.consultancy_projects`, in the same transaction as the log line. A name that isn't exactly one SAMSync customer or person refuses the save. An account manager set in ORBIT (or SAMSync) is marked, and the ServiceNow sync stops changing it. `db/056` copies what ORBIT had; `db/058` then takes ORBIT's copy out of `orbit.workspace`, only if `db/ops/orbit-shared-data-check.sql` finds every entry matched.
- **Outside `orbit`** it writes sign-ins in `shared.local_credentials`, the log, and the customer columns above (granted to `role_orbit_api` by `db/056`).

## Send an update

1. Push to a branch starting `orbit/`. GitHub checks it, tests it, and keeps both containers, tagged `sha-…`. Nothing goes live.
2. Look at the result under **Actions**.
3. Release from the repository's folder, signed in to Azure (`az login`). Without `-Apply` it only previews. It updates ORBIT and SAMSync together; see [`infra/README_AZURE_DEV.md`](../infra/README_AZURE_DEV.md):

```powershell
./infra/deploy.ps1 -Environment dev -ImageTag sha-1234567 -ApplyDatabase -Apply
```

To go back, run the command it prints.

## Check it

1. On the VPN, the address opens ORBIT's sign-in page. Off the VPN, it doesn't open.
2. Anybody active in the admin console signs in with their SAMSync password. Make sure at least one Admin there can get in.
3. As an Admin, open the admin console from SAMSync. Change something in ORBIT, and it shows on the console's audit page.

If it says "ORBIT isn't ready yet", the reason is in `ca-orbit-api-dev`'s log. The first page can take up to a minute: Azure puts ORBIT to sleep when nobody is using it.

## Before real customers

- Softcat's security sign-off, the Snyk scan, and Softcat's own Azure and GitHub.
- A database sign-in of ORBIT's own. It uses SAMSync's main one for now, as the old ORBIT did. This is all it needs, and every test runs with exactly these:

```sql
GRANT USAGE ON SCHEMA shared, orbit TO orbit_app;
GRANT SELECT ON shared.users TO orbit_app;
GRANT SELECT, UPDATE ON shared.local_credentials TO orbit_app;
GRANT INSERT ON shared.audit_log TO orbit_app;
GRANT SELECT, INSERT, UPDATE ON orbit.configurations TO orbit_app;
-- issue #24 (db/056 grants the same to role_orbit_api)
GRANT USAGE ON SCHEMA samsync TO orbit_app;
GRANT SELECT ON shared.accounts, samsync.account_profiles, samsync.lookup_catalog, samsync.consultancy_projects TO orbit_app;
GRANT INSERT (name, servicenow_account_id, created_by_user_id, updated_by_user_id), UPDATE (account_manager, account_manager_set_locally_at, updated_at, updated_by_user_id) ON shared.accounts TO orbit_app;
GRANT INSERT (account_id, created_by_user_id, updated_by_user_id), UPDATE (is_managed_service, intel_analyst_lookup_id, intel_analyst_user_id, cjt_contact_user_id, updated_at, updated_by_user_id) ON samsync.account_profiles TO orbit_app;
GRANT UPDATE (consultant_user_id, updated_at, updated_by_user_id) ON samsync.consultancy_projects TO orbit_app;
```

- `SSL Mode=VerifyFull` in the database connection, so ORBIT also checks it's talking to the right one.
- Database backups we have practised restoring.
- Take the made-up customers out: `--build-arg DEMO=false`, and the ones in `web`. Anybody on the VPN can open the pages themselves before signing in, so they must never hold a real name.
