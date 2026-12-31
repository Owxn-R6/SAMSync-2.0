# Roll back to a previous image

Images only. Database scripts are forward-only and are not undone.

## Symptoms

Errors or broken behaviour that started with a deploy.

## Checks

```powershell
az containerapp list -g $rg --query "[].{App:name, Image:properties.template.containers[0].image}" -o table
az containerapp job list -g $rg --query "[].{Job:name, Image:properties.template.containers[0].image}" -o table
git log --first-parent --oneline -10 origin/main
```

Pick the last good 7-character sha (normally the one recorded before the deploy). Check the scripts applied since then in `db/`: their headers say if older code cannot cope. `050` drops a table for good.

## Fix

```powershell
$sha = '<last-good-sha>'
# Every app and job to that commit. Preview first, then add -Apply
.\infra\deploy.ps1 -Environment dev -ImageTag sha-$sha -SkipDatabase
.\infra\deploy.ps1 -Environment dev -ImageTag sha-$sha -SkipDatabase -Apply
```

An older image may need settings that were removed since (for example the `SMTP_*` variables, now Admin console connections). Put them back if so.

## Verify

The image lists above show the old sha, every revision is `Healthy`, sign-in works and the failing action now works. Record what is live.
