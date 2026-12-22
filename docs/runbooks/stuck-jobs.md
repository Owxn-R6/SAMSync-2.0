# Engine backlog and stuck outbound jobs

Two queues: `platform.outbox_events` (notifications, sent by `ca-notify-engine-dev`) and `platform.outbound_sync_jobs` (writes to other systems, run by `ca-auto-engine-dev`).

## Symptoms

Notifications or emails do not arrive, scheduled rules do not run, or a change never reaches the other system.

`NotSent` is expected for ServiceNow: sending is switched off in code. Do not requeue those rows.

## Checks

```powershell
az containerapp logs show -g $rg -n ca-notify-engine-dev --tail 100 --type console
az containerapp logs show -g $rg -n ca-auto-engine-dev --tail 100 --type console
psql $db -c "SELECT status, count(*), min(created_at) FROM platform.outbox_events GROUP BY status"
psql $db -c "SELECT status, count(*), min(created_at) FROM platform.outbound_sync_jobs GROUP BY status"
psql $db -c "SELECT id, event_type, retry_count, left(last_error, 200) FROM platform.outbox_events WHERE status = 'DeadLetter' ORDER BY created_at DESC LIMIT 20"
```

## Fix

1. Fix the cause first: engine not running ([app-down.md](app-down.md)), or a bad connection ([connector-failure.md](connector-failure.md)).
2. Wake the engine by restarting its active revision. It picks up `Pending` work by itself.
3. Dead-lettered outbound jobs: Admin console, Connections, the outbound jobs tab, **Retry**.
4. Dead-lettered notifications, after the cause is fixed (sends only the channels that failed):

   ```powershell
   psql $db -c "UPDATE platform.outbox_events SET status='Pending', retry_count=0, last_error=NULL, processed_at=NULL WHERE id='<event-id>' AND status='DeadLetter'"
   ```

5. Outbound jobs left `Processing` (the engine stopped part way; nothing reclaims them). Check the other system first: a `Create` may already have happened, and requeuing it would make a duplicate.

   ```powershell
   psql $db -c "SELECT id, operation, entity_table, entity_id, created_at FROM platform.outbound_sync_jobs WHERE status='Processing'"
   psql $db -c "UPDATE platform.outbound_sync_jobs SET status='Failed', next_attempt_at=now() WHERE id='<job-id>' AND status='Processing'"
   ```

## Verify

Run the count queries again: `Pending` falls, no new `DeadLetter`, and a test notification arrives.
