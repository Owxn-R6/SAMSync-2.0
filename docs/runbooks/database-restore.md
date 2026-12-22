# Database restore (point in time)

A restore makes a **new** server holding the data as it was at a chosen time. The old server is left alone. Both databases, live and demo, come with it. Retention is 7 days and there is no geo backup (`infra/main.bicep`), so act quickly.

## Symptoms

Data deleted or corrupted by a user, script or bug, or the server is lost.

Anything written after the restore time will be missing. The product owner decides whether to switch, or to copy only the lost rows back.

## Checks

```powershell
az postgres flexible-server show -g $rg -n $server --query "{state:state, earliest:backup.earliestRestoreDate, retentionDays:backup.backupRetentionDays}" -o json
```

Note the last good time in UTC.

## Restore

```powershell
$new = "$server-restore"
az postgres flexible-server restore -g $rg --name $new --source-server $server --restore-time '<yyyy-MM-ddTHH:mm:ssZ>'
```

Then on the new server, copy the old one's settings:

- Networking: the same firewall rules, including Azure services access.
- Server parameter `azure.extensions` includes `citext` and `pgcrypto`.
- Alerts: `monitoring.bicep` with `postgresServerName=<new-server>`.

## Verify before switching

```powershell
$newDb = $db.Replace("host=$server.", "host=$new.")
psql $newDb -c "SELECT (SELECT count(*) FROM shared.accounts) AS accounts, (SELECT count(*) FROM shared.cases) AS cases, (SELECT count(*) FROM shared.users) AS users, (SELECT max(occurred_at) FROM shared.audit_log) AS latest_audit"
psql $newDb -c "SELECT max(script_name) FROM public.schema_migrations"
```

Check the lost data is there, and that the latest audit time is just before the restore time.

## Switch the apps

This interrupts users. Announce it, and stop scheduled jobs from writing to the old server while you work. Every app and job that holds `pg-conn` must change; the demo database is in `pg-demo-conn`.

```powershell
. .\infra\secret-args.ps1
$old = "$server.postgres.database.azure.com"; $next = "$new.postgres.database.azure.com"
try {
    foreach ($kind in 'containerapp', 'containerapp job') {
        $cmd = $kind -split ' '
        foreach ($name in (az @cmd list -g $rg --query "[].name" -o tsv)) {
            foreach ($secret in (az @cmd secret list -g $rg -n $name --query "[?name=='pg-conn' || name=='pg-demo-conn'].name" -o tsv)) {
                $value = az @cmd secret show -g $rg -n $name --secret-name $secret --query value -o tsv
                if (-not $value.Contains($old)) { Write-Warning "$name $secret does not point at $old"; continue }
                az @cmd secret set -g $rg -n $name --secrets "$secret=$(New-SecretArg $value.Replace($old, $next))" -o none
                Write-Host "$name $secret updated"
            }
        }
    }
} finally { Remove-SecretArgFiles; $value = $null }
foreach ($app in (az containerapp list -g $rg --query "[].name" -o tsv)) {
    $rev = az containerapp revision list -g $rg -n $app --query "[?properties.active].name | [0]" -o tsv
    az containerapp revision restart -g $rg -n $app --revision $rev
}
```

n8n, if used, has its own database settings: update those by hand. Apps using Key Vault: update the Key Vault secret instead.

Then sign in to all three apps and save a small test change. To go back, run the loop again with `$old` and `$next` swapped. Keep the old server until the owner agrees to delete it, and change `$server` in your notes and any Bicep parameters.

## Restore test procedure

Run before go-live and then at least twice a year. It does not touch the live apps.

- [ ] Note the start time, and row counts on the live database (the query above)
- [ ] Restore to `$server-test` at a time about an hour ago
- [ ] Set firewall and `azure.extensions`; connect with `psql`
- [ ] Row counts and latest audit time are what you expect for that time
- [ ] `schema_migrations` matches live
- [ ] The demo database is present and readable
- [ ] Note the end time (this is your measured recovery time)
- [ ] Delete the test server: `az postgres flexible-server delete -g $rg -n "$server-test"` (read the name twice before confirming)
- [ ] Record date, who, restore point, duration, pass/fail and problems on issue #281 or in private notes

Blob Storage is not covered by a database restore. Add its test when attachments move there (#16).
