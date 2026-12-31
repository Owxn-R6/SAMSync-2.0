# Next deploy checklist

Dev (`rg-samsync-orbit-dev-eu`) runs `sha-86cdfd0` (main up to PR #804, 31 December 2026), so the script table and the list of changes below are done and kept as the pattern for the next one. This page covers what has been merged since and is not deployed. Confirm what dev runs before you start (step 3): this page may be behind. Nothing here is deployed until the owner says so. Do the steps in order and stop at the first failure.

Set `$rg`, `$server` and `$db` as in [runbooks/README.md](runbooks/README.md#before-you-start).

## Before

- [ ] 1. Agree a quiet window and tell users what will change (end of this page).
- [ ] 2. Pick one commit on `main` and publish all images for it: `gh workflow run build-containers.yml --ref main` and `gh workflow run orbit-build.yml --ref main`, or wait for the scheduled runs (08:00, 12:00 and 16:00 UTC). Use the sha the runs actually built.
- [ ] 3. Record the current image of every app and job ([runbooks/rollback.md](runbooks/rollback.md#checks)) and the current UTC time (restore point).

## Database

Scripts are forward-only and safe to run more than once. **063, 065, 068, 069, 070, 072, 073, 074, 078, 080, 082, 083, 085, 087, 088, 092, 095, 096, 098, 099, 100 and 105 must run before the new images**: without 063, every case, note, HOT or document save fails.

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
| 080 | Rules may put a ServiceNow case request on the not sent list | Needs 070; before images |
| 082 | Most runs in an hour for each rule (60) | Before images |
| 083 | `shared.password_links`: set-your-password and reset links ([account-emails.md](account-emails.md)) | Before images |
| 085 | When a person last replied on a case | Before images |
| 086 | Escalation rule: limits in working hours, checked every 15 minutes | Replaces the old day settings |
| 087 | A database login per app, without passwords ([runbooks/app-db-logins.md](runbooks/app-db-logins.md)) | On dev an Entra admin grant is needed first (runbook step 1), or 087 stops |
| 088 | Grants the apps were missing | Before images |
| 092 | Admin-editable dropdown lists | Before images |
| 095 | Vendor cases linked by hand to customer cases | Before images |
| 096 | Problem records and suggestions | Before images |
| 098 | People picked from users; moves existing names onto user ids where they match one user | **Changes existing rows** |
| 099 | Account manager name list; tidies spacing and capitals on customers | **Changes existing rows** |
| 100 | Notification engine may write to the audit log | Before images |
| 105 | Connector rate limit shared between replicas | Before images |
| 108 | ITXM Specialist becomes a typed name with a self-maintaining list (#535); copies each customer's ITXM user or old list name into it, old columns kept | **Changes existing rows** |
| 124 | SLA policy a managed service customer can pick for case escalations (#547); empty for everyone, so no limit changes until an Admin adds policies and someone picks one | Before images |
| 136 | Parent account and contact "reports to" columns (#556); empty for everyone, no new grants | Before images (every app maps the columns) |
| 166 | Service Monitor releases, per-server update state and customers with updates off ([design/monitor-updates.md](design/monitor-updates.md)); only new tables | Before images |
| 167 | Lets Sync make the ServiceNow import due when a customer is mapped; until it runs, saving a mapping fails | Any time |
| 168 | A project's statement of work drives its tasks | Before images |
| 169 | Every project has a CJT; project hours can be part hours | Before images |
| 170 | Time taken per task, hours per SOW item, project alerts | Before images |
| 171 | Live data lock. **Switches to demo** the first time it runs; live stays locked until an Admin sets the unlock password | Before images |

The table does not list every script since the deployed commit. The full list is `git diff --name-status <deployed-sha> origin/main -- db`.

- [ ] 4. Dry run, live then demo: `.\db\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -DryRun`, then again with `-Demo`. Expect as `Run` only the numbered scripts added since the deployed commit (and, with `-Demo`, the files in `db/demo/`). Anything else: stop. Load the demo data only after the new images are running, or the old staff mirror archives the demo staff again. Expected and harmless: "has changed since it was recorded" for 001, 011, 012, 013, 020 and 023 (#514 made their `CREATE ROLE` race-safe; they stay `Skip`, and the roles already exist).
- [ ] 5. Apply: `infra\deploy.ps1` with `-ApplyDatabase` does live and demo in step 6, or run the two commands without `-DryRun`.

## Release

- [ ] 6. Preview, then release every app and job on the same sha (see [infra/README_AZURE_DEV.md](../infra/README_AZURE_DEV.md)):

```powershell
.\infra\deploy.ps1 -Environment dev -ImageTag "sha-<commit>"
.\infra\deploy.ps1 -Environment dev -ImageTag "sha-<commit>" -ApplyDatabase -Apply
```

- [ ] 7. Optional, only if the owner wants the Bicep applied this time: add `-Infrastructure` and read the what-if. Since #399 it should only remove `VISUAL_WORKFLOW_URL` (n8n), `SAMSYNC_API_URL`, `ORBIT_API_URL` and `ORBIT_LOCK_KEY` with its secret, plus (since #443) the ORBIT API's unused `AZURE_CLIENT_ID`, `STORAGE_ACCOUNT_URL`, `PDF_RENDERER_URL`, `NOTIFY_ENGINE_URL` and `AUTO_ENGINE_URL`, so the first `-Apply` needs `-AllowRemove`. It also adds `SAMSYNC_SITE_URL` to the Sync API (without it no password link is made), the `/health/live` and `/health/ready` probes and the `pg-admin-password` secret. It also removes `AUTH_ACCEPT_LEGACY_SIGNATURES` (nothing reads it any more) and adds the alerts from `monitoring.bicep`.

## Smoke checks

- [ ] 7a. Service Monitor updates (#755): the images need the private blob container `monitor-releases`, which `main.bicep` adds (step 7 with `-Infrastructure`; the admin app also makes it on the first release check). No new roles. Until a signing key is in `update-keys.json` the console says signed releases aren't set up.
- [ ] 8. Every app is on the new sha and `Healthy`; the Flexera case job shows the new image. Delete the removed `job-flexera-release-notes-dev` job by hand if it is still there.
- [ ] 9. Sign in to SAMSync, ORBIT and the Admin console. Open Accounts, Cases and an account; save a note and a case change (proves 063).
- [ ] 10. Admin console, Import: dry run a small customers CSV, apply it, then undo the batch.
- [ ] 11. SAMSync, Accounts: tick two rows, mass update one field, check the audit log.
- [ ] 12. Admin console, Automation: an event rule's dry run on a case number says what it would do and changes nothing. New rules start switched off.
- [ ] 13. Admin console, Connections: the List view, a new connection with default data sets, and Poll all now on one customer. ServiceNow page: Automatic raising shows as off.
- [ ] 14. Admin console, Database: live tables are listed and a row preview works. A case shows Raised via.
- [ ] 15. Start the poller and Flexera case jobs once; both succeed. Switch to demo mode and back.
- [ ] 16. Sync: the Problems page opens, a vendor case shows its customer case, and an account's people pickers list users. Admin console, Settings: Dropdown lists and Account managers list values. An account's ITXM Specialist suggests names already in use and takes a new one.
- [ ] 17. Only if step 7 was done and an Email connection is on: Forgot password sends a link that works once.
- [ ] 18. Record sha, scripts applied, time and who.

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
- Sync has problem records and links between vendor and customer cases.
- Forgot password and set-your-password emails (once an Email connection is on).
- Escalations count working hours and go to the Leads of the owner's team, who acknowledge them.
- People are picked from users, and dropdowns filter as you type.
- Sync and ORBIT show demo data until an Admin unlocks live in the Admin console.
- ServiceNow: still nothing is sent. Automatic raising exists but is off.
