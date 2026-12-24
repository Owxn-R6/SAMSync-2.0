# Next deploy checklist

Dev (`rg-samsync-orbit-dev-eu`) runs `sha-3aa82c9` (main up to PR #394). The earlier checklist (from `sha-fb16c08`, PRs #245 to #302) is done. This page covers what has been merged since and is not deployed. Nothing here is deployed until the owner says so. Do the steps in order and stop at the first failure.

Set `$rg`, `$server` and `$db` as in [runbooks/README.md](runbooks/README.md#before-you-start).

## Before

- [ ] 1. Agree a quiet window and tell users what will change (end of this page).
- [ ] 2. Pick one commit on `main` and publish all images for it: `gh workflow run build-containers.yml --ref main` and `gh workflow run orbit-build.yml --ref main`, or wait for the scheduled runs (08:00, 12:00 and 16:00 UTC). Use the sha the runs actually built.
- [ ] 3. Record the current image of every app and job ([runbooks/rollback.md](runbooks/rollback.md#checks)) and the current UTC time (restore point).

## Database

Scripts are forward-only and safe to run more than once. **063, 065, 068, 069, 070, 072, 073, 074, 078 and 083 must run before the new images**: without 063, every case, note, HOT or document save fails.

| Script | Does | Note |
|---|---|---|
| 063 | `platform.app_events`: what happened in the app, for event rules | Before images |
| 065 | Rule notes (`source_app` `automation`) and engine grants for record actions | Before images |
| 066 | `OutgoingWebhook` connection type | Before anyone adds one |
| 067 | Retired Managed Service Types on demo accounts become Tier 1 / Tier 2 | Changes demo data only |
| 068 | `platform.bulk_import_batches` and Admin console grants for Import | Before images |
| 069 | ServiceNow automatic raising settings (off), ServiceNow ids on ORBIT requests | Before images |
| 070 | Health check "Create case": ORBIT's case request rules shared with SAMSync, still only `NotSent` | Before images |
| 072 | A new account's device count starts empty, not 0 | Before images |
| 073 | Snow Atlas licences as account products, where a device count came from, engine grants. **Clears device counts of exactly 1000 that nobody set**, on live and demo | Before images; step 3's restore point is the way back |
| 074 | "Raised via" on cases, filled in for existing ones | Before images |
| 078 | "Poll all now" runs and their progress | Before images |
| 083 | `shared.password_links`: set-your-password and reset links ([account-emails.md](account-emails.md)) | Before images |

- [ ] 4. Dry run, live then demo: `.\db\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -DryRun`, then again with `-Demo`. Expect exactly the scripts above as `Run`. Anything else: stop.
- [ ] 5. Apply: `infra\deploy.ps1` with `-ApplyDatabase` does live and demo in step 6, or run the two commands without `-DryRun`.

## Release

- [ ] 6. Preview, then release every app and job on the same sha (see [infra/README_AZURE_DEV.md](../infra/README_AZURE_DEV.md)):

```powershell
.\infra\deploy.ps1 -Environment dev -ImageTag "sha-<commit>"
.\infra\deploy.ps1 -Environment dev -ImageTag "sha-<commit>" -ApplyDatabase -Apply
```

- [ ] 7. Optional, only if the owner wants the Bicep applied this time: add `-Infrastructure` and read the what-if. Since #399 it should only remove `VISUAL_WORKFLOW_URL` (n8n), `SAMSYNC_API_URL`, `ORBIT_API_URL` and `ORBIT_LOCK_KEY` with its secret, plus (since #443) the ORBIT API's unused `AZURE_CLIENT_ID`, `STORAGE_ACCOUNT_URL`, `PDF_RENDERER_URL`, `NOTIFY_ENGINE_URL` and `AUTO_ENGINE_URL`, so the first `-Apply` needs `-AllowRemove`. It also sets `AUTH_ACCEPT_LEGACY_SIGNATURES=false` (the code already refuses old signatures without it) and adds the alerts from `monitoring.bicep`.

## Smoke checks

- [ ] 8. Every app is on the new sha and `Healthy`; both Flexera jobs show the new image.
- [ ] 9. Sign in to SAMSync, ORBIT and the Admin console. Open Accounts, Cases and an account; save a note and a case change (proves 063).
- [ ] 10. Admin console, Import: dry run a small customers CSV, apply it, then undo the batch.
- [ ] 11. SAMSync, Accounts: tick two rows, mass update one field, check the audit log.
- [ ] 12. Admin console, Automation: an event rule's dry run on a case number says what it would do and changes nothing. New rules start switched off.
- [ ] 13. Admin console, Connections: the List view, a new connection with default data sets, and Poll all now on one customer. ServiceNow page: Automatic raising shows as off.
- [ ] 14. Admin console, Database: live tables are listed and a row preview works. A case shows Raised via.
- [ ] 15. Start the poller and Flexera case jobs once; both succeed. Switch to demo mode and back.
- [ ] 15b. Note attachments to Blob Storage (issue #16). New attachments go to the `samsync-docs` container from the first save on the new image; old ones stay inline and still download until this moves them. Once, after step 8 (safe to repeat; it touches only entries that are still inline, live under `live/`, demo under `demo/`):
  `az containerapp exec -g $rg -n ca-samsync-api-dev --command "dotnet SamSync.Api.dll migrate-note-attachments"`
  It prints how many attachments it moved per database. Then open a note with an old attachment and download it.
- [ ] 16. Record sha, scripts applied, time and who.

## Rollback

Put the images from step 3 back ([runbooks/rollback.md](runbooks/rollback.md)). Database scripts stay; the older code ignores the new tables. A point-in-time restore ([runbooks/database-restore.md](runbooks/database-restore.md)) is the last resort and loses newer data.

## Changes users will notice

- Cases: vendor cases are hidden by default, with a Show vendor cases toggle.
- Lists load faster and refresh only what changed.
- Admins get an Import page and mass update on Accounts, Consultancy, Cases and Contacts.
- Automation rules can start from app events and act on the record; all new rules start switched off.
- Snow Atlas Extenders show green, amber or red.
- Cases show Raised via, and health check advice has Create case (kept as not sent).
- New accounts start with an empty device count; Snow Atlas fills it where nobody typed one.
- Admins get a read-only Database page, and Poll all now shows live progress.
- ServiceNow: still nothing is sent. Automatic raising exists but is off.
