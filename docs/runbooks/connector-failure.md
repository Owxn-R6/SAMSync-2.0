# Connector sync failing

## Symptoms

Data from a connected system is stale, a dataset shows a failed last poll, or an alert says a circuit is open (after 5 failures in a row).

## Checks

Admin console, Connections: the connection's circuit state and last error, then **Test**.

```powershell
psql $db -c "SELECT connection_name, platform_type, is_enabled, circuit_state, consecutive_failures, left(last_error, 200) FROM shared.platform_connections WHERE archived_at IS NULL ORDER BY connection_name"
psql $db -c "SELECT c.connection_name, d.dataset_key, d.is_enabled, d.last_polled_at, d.last_poll_status, left(d.last_error, 200) FROM shared.connection_datasets d JOIN shared.platform_connections c ON c.id = d.connection_id ORDER BY d.last_polled_at DESC NULLS LAST"
az containerapp logs show -g $rg -n ca-auto-engine-dev --tail 100 --type console
az containerapp job execution list -g $rg -n job-connector-poller-dev -o table
az containerapp job execution list -g $rg -n job-flexera-cases-dev -o table
az containerapp job execution list -g $rg -n job-flexera-release-notes-dev -o table
```

## Fix

| Error | Do |
|---|---|
| 401/403, sign-in failed | Get a new credential from the platform owner, enter it on the connection, **Test** |
| Cannot decrypt the secret | The engine's encryption key differs from the Admin console's: [key-rotation.md](key-rotation.md) |
| 429 or timeouts | Lower the connection's rate limit or poll less often; check the vendor's status page |
| Address blocked | Outbound addresses are validated. Correct the URL on the connection; do not bypass the check |
| Keeps failing and harming data or quota | Switch the connection off while you investigate |

Then **Try again** (shown after failures) and **Poll Now**. For the scheduled jobs: `az containerapp job start -g $rg -n <job-name>`.

## Verify

The dataset's last poll succeeds, the circuit is `Closed`, and a known record shows the latest value in SAMSync.
