# Operations runbooks

For SAMSync 2.0, ORBIT and the Admin console on Azure Container Apps (issue #281). This repository is public: keep names, addresses, IPs and passwords out of these pages.

| Problem or task | Runbook |
|---|---|
| App down or unhealthy revision | [app-down.md](app-down.md) |
| A release broke something | [rollback.md](rollback.md) |
| Notifications or outbound jobs stuck | [stuck-jobs.md](stuck-jobs.md) |
| Connector sync failing | [connector-failure.md](connector-failure.md) |
| Set up and validate a new connection | [connection-onboarding.md](connection-onboarding.md) |
| Data lost or damaged; restore test | [database-restore.md](database-restore.md) |
| Rotate the signing key or connector encryption key | [key-rotation.md](key-rotation.md) |
| Apps' own database logins: roll out, check, roll back | [app-db-logins.md](app-db-logins.md) |
| Reset the demo database | [demo-reset.md](demo-reset.md) |
| Add a user or change a role | [users-and-roles.md](users-and-roles.md) |
| Refresh the Admin console docs (weekly) | [docs-refresh.md](docs-refresh.md) |

Deploying: [../next-deploy-checklist.md](../next-deploy-checklist.md).

## Before you start

Windows PowerShell, from the repository root, after `az login`:

```powershell
$rg = 'rg-samsync-orbit-dev-eu'
$server = '<postgres-server-name>'   # az postgres flexible-server list -g $rg --query "[].name" -o tsv
$db = "host=$server.postgres.database.azure.com port=5432 dbname=samsync_orbit_dev user=pgadmin sslmode=require"
```

- `psql` asks for the password. Never put a password in a command or in the connection string.
- Secrets passed to `az` go through a temp file: dot-source `infra/secret-args.ps1`, use `New-SecretArg`, then `Remove-SecretArgFiles`.
- `psql` needs your address allowed on the database server (portal: the server, Networking). Remove the rule when you finish.
- The apps may be limited to the corporate VPN. Connect to it before testing in a browser.
- The demo database is `samsync_orbit_demo`.

## Who to contact

| Role | Name / channel | When |
|---|---|---|
| Product owner | `<name>` | Outage over 30 minutes, data loss, restore decisions |
| Developer on call | `<name>` | Any failed runbook step |
| Azure subscription owner | `<name>` | Platform, quota, billing or access problems |
| Security / privacy | `<mailbox>` | Suspected leak or unauthorised access, straight away |
| Vendor support (Microsoft, Flexera, ServiceNow) | `<portal or contract ref>` | Fault on the vendor's side |

Keep the filled-in list in private notes, not here.
