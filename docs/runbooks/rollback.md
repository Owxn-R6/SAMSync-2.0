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
# SAMSync site, API and both engines
.\infra\rollback-dev.ps1 -Sha $sha -ResourceGroupName $rg
# Everything the script does not cover
az containerapp update -g $rg -n ca-admin-dev      --image "ghcr.io/owxn-r6/samsync-admin:sha-$sha" -o none
az containerapp update -g $rg -n ca-orbit-api-dev  --image "ghcr.io/owxn-r6/orbit-api:sha-$sha" -o none
az containerapp update -g $rg -n ca-orbit-site-dev --image "ghcr.io/owxn-r6/orbit-site:sha-$sha" -o none
foreach ($job in 'job-flexera-cases-dev', 'job-flexera-release-notes-dev') {
    az containerapp job update -g $rg -n $job --image "ghcr.io/owxn-r6/samsync-flexera-cases:sha-$sha" -o none
}
```

An older image may need settings that were removed since (for example the `SMTP_*` variables, now Admin console connections). Put them back if so.

## Verify

The image lists above show the old sha, every revision is `Healthy`, sign-in works and the failing action now works. Record what is live.
