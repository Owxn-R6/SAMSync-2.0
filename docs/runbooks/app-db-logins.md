# Each app signs in to the database as itself (issue #37)

Until this change every app (Sync API, ORBIT, the Admin console, the notifications and automation engines and the Flexera cases job) signed in to PostgreSQL as the admin login `pgadmin`. An admin ignores grants, so a bug or a leaked connection string could read or change anything, and nobody noticed when a grant was missing.

Now each app has its own login, a member of the group role that already holds its grants. `pgadmin` is kept only for the db scripts and admin work.

| App | Login | Member of | Databases |
|---|---|---|---|
| Sync API (`ca-samsync-api`) | `app_samsync_api` | `role_samsync_api` | live and demo |
| ORBIT (`ca-orbit-api`) | `app_orbit_api` | `role_orbit_api` | live and demo |
| Admin console (`ca-admin`) | `app_admin_api` | `role_admin_api` | live and demo |
| Notifications engine (`ca-notify-engine`) | `app_notify_engine` | `role_notify_engine` | live |
| Automation engine (`ca-auto-engine`) | `app_auto_engine` | `role_auto_engine` | live |
| Flexera cases job (`job-flexera-cases`) | `app_flexera_cases` | `role_auto_engine` | live |

The connector poller and the release notes job have no database connection. Logins belong to the whole server, so one login works on both databases; the db scripts give the grants on each.

## How it fits together

- `db/087_app_logins.sql` makes the logins with no password (a login without one can't sign in) and adds each to its group.
- `db/088_app_login_grants.sql` adds the grants the apps were missing. `AppLoginGrantsTests` lists what each app's code reads and writes, checks it on a live and a demo database, and runs the riskiest paths as each login. Add to its lists when an app starts using a new table.
- `infra/deploy.ps1 -Infrastructure -AppDbLogins` makes a 40-character password for each app still on `pgadmin`, sets it with `db/apply-db.ps1 -LoginPasswords`, and passes it to `main.bicep` (`appDbPasswords`), which writes it into that app's `pg-conn` and `pg-demo-conn` secrets. The passwords exist only there: never in the repo, and later deploys read them back from the running apps.
- The admin password moves to the Sync API's `pg-admin-password` secret, which no setting refers to, so the app never sees it. `deploy.ps1` reads it from there.
- The Admin console's Database page reads only `pg_catalog`, which every login may read, so it needs no extra role. Previewing rows works for the tables `role_admin_api` may read and says so for the others. Its "Apps currently connect as: pgadmin" notice goes away once the Admin console signs in as `app_admin_api`.

Later, Entra (managed identity) sign-in can replace the passwords: make an Entra principal per app's `mi-*` identity, grant it the same group role, and change the connection strings. The grants stay as they are.

## Rollout

Do it outside working hours. Every step before 4 changes nothing the apps use.

1. **One-off, by an Entra admin of the server.** On dev, `role_admin_api` was made by an Entra admin, so `pgadmin` may not add members to it, and 087 stops with that message until this is run. Sign in with a token (Windows PowerShell):

   ```powershell
   $env:PGPASSWORD = az account get-access-token --resource-type oss-rdbms --query accessToken -o tsv
   psql "host=$server.postgres.database.azure.com port=5432 dbname=samsync_orbit_dev user=<your Entra sign-in> sslmode=require" -c "GRANT role_admin_api TO pgadmin WITH ADMIN OPTION, INHERIT FALSE, SET FALSE;"
   Remove-Item Env:PGPASSWORD
   ```

   `INHERIT FALSE, SET FALSE` lets `pgadmin` hand the role out without taking its grants itself.

2. **Dry run.** Shows the scripts that would run (087 and 088 on live and demo), the login each app would move to, and the Bicep what-if (the `pg-conn`, `pg-demo-conn` secrets change and `pg-admin-password` is added; nothing is removed):

   ```powershell
   .\infra\deploy.ps1 -Environment dev -ImageTag <the running sha> -Infrastructure -AppDbLogins
   ```

3. **Database.** Runs 087 and 088 on live and demo. The apps still sign in as `pgadmin`, so nothing changes for them:

   ```powershell
   .\infra\deploy.ps1 -Environment dev -ImageTag <the running sha> -ApplyDatabase -Apply
   ```

   Check: `psql $db -c "SELECT r.rolname, g.rolname FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member JOIN pg_roles g ON g.oid = m.roleid WHERE r.rolname LIKE 'app\_%'"` lists six logins, each with its group.

4. **Switch.** Sets the passwords, then applies `main.bicep`, which gives every app a new revision with its own login:

   ```powershell
   .\infra\deploy.ps1 -Environment dev -ImageTag <the running sha> -Infrastructure -AppDbLogins -Apply
   ```

5. **Smoke checks** (deploy.ps1 checks the sites and that each new revision came up). Then by hand:

   | App | Check |
   |---|---|
   | Sync | Sign in; open a customer, a case and the Calendar; save a note; generate a document preview. In demo mode, open a customer |
   | ORBIT | Sign in; open a customer; change its account manager and save |
   | Admin console | Sign in; Database page, a table: "Apps currently connect as: app_admin_api" and the "not enforced yet" notice is gone; Document Studio preview with a customer; switch to demo and back |
   | Notifications engine | A new notification reaches the bell within a few minutes |
   | Automation engine | Admin console, Automation: run a rule now; Connections: test a connection |
   | Flexera cases job | `az containerapp job start -n job-flexera-cases-dev -g $rg`, then its execution succeeds |

   And no permission errors since the switch:

   ```powershell
   az monitor log-analytics query -w <workspace id> --analytics-query "ContainerAppConsoleLogs_CL | where TimeGenerated > ago(30m) | where Log_s has 'permission denied' or Log_s has '42501' | project TimeGenerated, ContainerAppName_s, Log_s" -o table
   ```

   A `permission denied for table X` names the missing grant: switch that app back (below), add the grant in a new db script and a line in `AppLoginGrantsTests`, and try again.

## Rollback

Every app back to `pgadmin` (the database changes can stay: the logins and grants harm nothing):

```powershell
.\infra\deploy.ps1 -Environment dev -ImageTag <the running sha> -Infrastructure -AdminDbLogin -Apply
```

Faster, for one app, without Bicep (an app, not a job; for a job use `az containerapp job secret set`, and the next run picks it up):

```powershell
. .\infra\secret-args.ps1
$admin = az containerapp secret show -g $rg -n ca-samsync-api-dev --secret-name pg-admin-password --query value -o tsv
$hostName = "$server.postgres.database.azure.com"
try {
    az containerapp secret set -g $rg -n <app> --secrets "pg-conn=$(New-SecretArg "Host=$hostName;Database=samsync_orbit_dev;Username=pgadmin;Password=$admin;Ssl Mode=Require;")" "pg-demo-conn=$(New-SecretArg "Host=$hostName;Database=samsync_orbit_demo;Username=pgadmin;Password=$admin;Ssl Mode=Require;")" -o none
    az containerapp revision restart -g $rg -n <app> --revision (az containerapp show -g $rg -n <app> --query properties.latestRevisionName -o tsv)
} finally { Remove-SecretArgFiles; $admin = $null }
```

Leave out `pg-demo-conn` for the notify engine and the job, which have only `pg-conn`. The automation engine has both: its demo feed writes made-up readings to the demo database (issue #561). The next `deploy.ps1 -Infrastructure` keeps that app on `pgadmin`, because an app keeps the login it runs with.

## Rotating an app's password

Switch the app back to `pgadmin` (rollback above), then run step 4 again: an app on `pgadmin` gets a new password.
