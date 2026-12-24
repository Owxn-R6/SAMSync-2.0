# App down or unhealthy revision

Set up variables as in [README.md](README.md#before-you-start).

## Symptoms

A page does not load or returns 502/503, the "Can't reach ..." banner shows, or an alert reports restarts or 5xx errors.

One slow first request outside working hours is normal: apps scale to zero.

## Checks

```powershell
az containerapp list -g $rg --query "[].{App:name, Status:properties.runningStatus, Image:properties.template.containers[0].image}" -o table
$app = 'ca-samsync-api-dev'
az containerapp revision list -g $rg -n $app --query "[].{Revision:name, Active:properties.active, Health:properties.healthState, Created:properties.createdTime}" -o table
az containerapp logs show -g $rg -n $app --tail 100 --type console
az containerapp logs show -g $rg -n $app --tail 50 --type system    # image pull and probe failures
az postgres flexible-server show -g $rg -n $server --query state -o tsv
```

Health paths: `/api/health` on the SAMSync site and API and the Admin console, `/health` on the engines and ORBIT.
The probes Container Apps uses are `/health/live` (never checks the database, so a database outage doesn't restart the apps) and `/health/ready` (503 `down` while the database can't be reached, which takes the replica out of rotation) on the API, the engines, the Admin console and ORBIT. Every app's replicas not ready at once usually means the database.

## Fix

| What you see | Do |
|---|---|
| Database state is not `Ready` | `az postgres flexible-server start -g $rg -n $server`, or check Azure Service Health |
| Broke straight after a deploy | [rollback.md](rollback.md) |
| `ImagePullBackOff` or unauthorised | The tag does not exist, or the registry token on the app has expired. Check the tag, then renew the token |
| "must be set" in the logs at start-up | A setting or secret is missing. Compare with `az containerapp show -g $rg -n $app --query "properties.template.containers[0].env[].name" -o tsv` |
| Hung, nothing obvious | `az containerapp revision restart -g $rg -n $app --revision <active-revision>` |

## Verify

The active revision is `Healthy`, you can sign in to SAMSync, ORBIT and the Admin console, and the logs show no new errors for a few minutes.
