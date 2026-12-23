# One-off operations scripts

Run these by hand. They are not migrations and are not part of `apply-db.ps1`.

Leave the password out of the connection string, so it doesn't end up in your shell history or the process list. `psql` asks for it (or reads `$env:PGPASSWORD`).

## `servicenow-test-cleanup.sql`

This script removes everything that a ServiceNow test connection brought into the dev database. That includes the accounts, contacts and cases it created, the ServiceNow identifiers, the audit rows, the raw connector records, the encrypted secret and the connection itself. Rows that existed before the test and were only updated are counted, not deleted.

It does a dry run by default. To delete for real:

```powershell
psql "host=<server>.postgres.database.azure.com dbname=samsync_orbit_dev user=pgadmin sslmode=require" -c "SET sn_cleanup.commit = 'on'" -f db/ops/servicenow-test-cleanup.sql
```

### Safe read-only test against a production ServiceNow

1. Add the connection with **Is enabled** off, and leave its account empty. Each dataset is pulled into a new account unless an account already has its ServiceNow ID.
2. Add the datasets in this order, each with a filter that limits it to ONE account:
   - `accounts`: `{"query":"number=ACC0000000"}`
   - `contacts`: `{"query":"account.number=ACC0000000"}`
   - `cases`: `{"query":"account.number=ACC0000000"}`, with the direction left on **Inbound (read only)**
3. Enable the connection, then use **Poll** on each dataset in the order above.
4. When you are done, run the cleanup script.

SAMSync only writes cases back to ServiceNow when the connection is enabled and its `cases` dataset is enabled and set to Bidirectional or Outbound.

## `remove-made-up-data-from-live.sql`

Issue #140. Made-up customers now live only in the separate demo database. This removes the ones that the old `apply-db.ps1` put into the live dev database: the 21 sample customers from `003` and `007` (and everything hanging off them), 003's sample products and notification. The six sample staff (`@dev.example`) are archived rather than deleted. It refuses to run against a database whose name contains `demo`, and stops if any targeted account looks real.

It does a dry run by default. To remove for real:

```powershell
psql "host=<server>.postgres.database.azure.com dbname=samsync_orbit_dev user=pgadmin sslmode=require" -c "SET demo_cleanup.commit = 'on'" -f db/ops/remove-made-up-data-from-live.sql
```

## `orbit-shared-data-check.sql`

Read only (issue #24). Lists every customer, account manager, contact and aligned consultant ORBIT keeps in its saved work, next to what the shared tables say, with a status for each. Run it before `db/056` to see what will be copied, and after it to see what is left. `db/058` only takes ORBIT's copy out when every row is `same` or `not_shared` and there are no practice cases.

```powershell
psql "host=<server>.postgres.database.azure.com dbname=samsync_orbit_dev user=pgadmin sslmode=require" -f db/ops/orbit-shared-data-check.sql
```
