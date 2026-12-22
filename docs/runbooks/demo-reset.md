# Reset the demo database

Deletes `samsync_orbit_demo` and builds it again with fresh made-up data. Everything typed into demo mode is lost. Live data is in a different database and is not touched.

## Symptoms

Demo data is messy, dates look old, or a demo is about to start.

## Checks

- Nobody is using demo mode: Admin console, Overview, switch the data mode to **Live**.
- The name below ends in `_demo`. Read it twice.
- You have the database password.

## Fix

```powershell
az postgres flexible-server db delete -g $rg --server-name $server --database-name samsync_orbit_demo
.\db\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -Demo
```

If the delete says the database is in use, restart the active revisions of the SAMSync API, ORBIT API and Admin console and try again straight away. `apply-db.ps1 -Demo` creates the database, runs every script and loads the seed.

Then restart the Admin console so it adds the document templates:

```powershell
$rev = az containerapp revision list -g $rg -n ca-admin-dev --query "[?properties.active].name | [0]" -o tsv
az containerapp revision restart -g $rg -n ca-admin-dev --revision $rev
```

## Verify

Switch to demo mode: made-up customers appear in SAMSync, and Document Studio lists the Statement of Work template. Switch back to **Live** when finished.
