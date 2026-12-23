# Next deploy checklist

Deploys current `main` to the existing dev environment (`rg-samsync-orbit-dev-eu`), which runs `sha-fb16c08`. Covers PRs #245 to #302. Do the steps in order and stop at the first failure.

Set `$rg`, `$server` and `$db` as in [runbooks/README.md](runbooks/README.md#before-you-start).

## Before

- [ ] 1. Agree a quiet window and tell users what will change (end of this page).
- [ ] 2. Pick one commit on `main`: `$sha = (git rev-parse --short=7 origin/main)`. Publish all images for it and wait for both runs to succeed:
  `gh workflow run build-containers.yml --ref main` and `gh workflow run orbit-build.yml --ref main`.
  If `main` moves before the runs start, use the sha they actually built.
- [ ] 3. Record the current image of every app and job (the two list commands in [runbooks/rollback.md](runbooks/rollback.md#checks)) and the current UTC time (restore point).

## Database

Scripts are forward-only. **046, 047, 048, 051, 052, 053 and 055 must run before the new images.** 043, 044, 045 and 049 are safe before them too, so apply the lot now.

| Script | Does | Note |
|---|---|---|
| 043 | ORBIT health score history view | Trend line on the account page |
| 044 | Marks Resolved and Closed cases inactive | Changes data |
| 045 | One built-in automation rule per job | Duplicates are kept, switched off |
| 046 | Contact stakeholder role and influence | Before images |
| 047 | Escalation grants | Before images |
| 048 | ServiceNow `NotSent` status; queued jobs become `NotSent`; removes placeholder job | Before images |
| 049 | Email, webhook and Azure OpenAI connection types | |
| 050 | **Drops `orbit.read_snapshots`. Cannot be undone** | Only held demo data |
| 051 | ServiceNow codes and ORBIT case requests | Before images |
| 052 | Weekly digest grants for the automation engine | Before images |
| 053 | Rule builder: cron schedule and per-rule run history | Before images |
| 055 | Rule builder: secrets for "API call comes in" rules | Before images |
| 069 | ORBIT case requests: a new one when a closed problem comes back, ServiceNow ids for names. Automatic raising settings, off | Before images |
| 070 | Health check "Create case": ORBIT's case request rules shared with SAMSync, still only `NotSent` | Before images |

- [ ] 4. Dry run both databases. Expect exactly 043 to 053 and 055 as `Run`, everything else `Skip`. Anything else: stop.
  `.\db\apply-db.ps1 -PostgresServerName $server -ResourceGroupName $rg -DryRun`, then again with `-Demo`.
- [ ] 5. Apply to live, then demo: the same two commands without `-DryRun`.

## Settings

- [ ] 6. Give the notification engine the connector encryption key (#289), before anyone adds an email or webhook connection, or those deliveries fail. If the automation engine uses Key Vault instead, set `KEY_VAULT_URL` and `AZURE_CLIENT_ID` and grant Key Vault Secrets User.

```powershell
. .\infra\secret-args.ps1
$key = az containerapp secret show -g $rg -n ca-auto-engine-dev --secret-name connector-encryption-key --query value -o tsv
try { az containerapp secret set -g $rg -n ca-notify-engine-dev --secrets "connector-encryption-key=$(New-SecretArg $key)" -o none }
finally { Remove-SecretArgFiles; $key = $null }
az containerapp update -g $rg -n ca-notify-engine-dev --set-env-vars CONNECTOR_ENCRYPTION_KEY=secretref:connector-encryption-key -o none
```

- [ ] 7. Give the automation engine the SAMSync site address, or links in weekly digest emails are paths only:

```powershell
$site = az containerapp show -g $rg -n ca-samsync-site-dev --query properties.configuration.ingress.fqdn -o tsv
az containerapp update -g $rg -n ca-auto-engine-dev --set-env-vars "SAMSYNC_SITE_URL=https://$site" -o none
```

## Images, all on the same sha

If PR #303 has been merged, `.\infra\deploy.ps1 -Environment dev -ImageTag "sha-$sha"` previews pinning every app and job to the commit, and adding `-Apply` does it, in place of steps 8 to 11. It does not replace steps 6 and 7 (without `-Infrastructure` it only changes images).

- [ ] 8. SAMSync API, engines, Admin console, SAMSync site:

```powershell
$apps = @{ 'ca-samsync-api-dev' = 'samsync-api'; 'ca-auto-engine-dev' = 'samsync-automation'; 'ca-notify-engine-dev' = 'samsync-notifications'; 'ca-admin-dev' = 'samsync-admin'; 'ca-samsync-site-dev' = 'samsync-site' }
foreach ($app in 'ca-samsync-api-dev', 'ca-auto-engine-dev', 'ca-notify-engine-dev', 'ca-admin-dev', 'ca-samsync-site-dev') {
    az containerapp update -g $rg -n $app --image "ghcr.io/owxn-r6/$($apps[$app]):sha-$sha" -o none
    if ($LASTEXITCODE) { throw "Failed on $app" }
}
```

- [ ] 9. ORBIT API and site. The script also sets the new ORBIT-to-SAMSync link. It needs `$env:ALLOWED_CLIENT_IP`, and its default resource group is wrong for this environment, so pass it:
  `.\infra\deploy-orbit-dev.ps1 -ResourceGroup $rg -Tag "sha-$sha"`
- [ ] 10. Flexera case job (also gives it the database and encryption key): `.\infra\add-flexera-cases-job-dev.ps1 -ImageTag "sha-$sha"`
- [ ] 11. Flexera release notes job: `az containerapp job update -g $rg -n job-flexera-release-notes-dev --image "ghcr.io/owxn-r6/samsync-flexera-cases:sha-$sha" -o none`

## After

- [ ] 12. Restart the Admin console so it seeds document templates into live and demo (see [runbooks/demo-reset.md](runbooks/demo-reset.md#fix) for the restart commands).
- [ ] 13. Remove the forced page breaks from the Statement of Work template already in the database (the seeder never overwrites it). Run on live, and on demo if it had the template before this deploy. Or untick "Page break before" on the four sections in Document Studio.

```powershell
@'
UPDATE shared.document_templates SET updated_at = now(), schema_json = jsonb_set(schema_json, '{sections}', (
    SELECT jsonb_agg(CASE WHEN s->>'sectionKey' IN ('sow-agreement','sow-introduction','sow-scope','sow-governance')
                          THEN jsonb_set(s, '{pageBreakBefore}', 'false') ELSE s END ORDER BY n)
    FROM jsonb_array_elements(schema_json->'sections') WITH ORDINALITY AS t(s, n)))
WHERE template_key = 'statement-of-work';
'@ | psql $db -v ON_ERROR_STOP=1
```

Expect `UPDATE 1`. This replaces any other choice made for those four page breaks.

- [ ] 14. In the Admin console, Connections, add and **Test** each:
  - Flexera, Support cases (on the existing Flexera Community connection: username and password)
  - Email, alerts and AI: Email, Chat alerts, Azure OpenAI
  An added connection that is switched off turns that feature off; it does not fall back to the old setting.
- [ ] 15. Only when step 14 passes and you no longer expect to roll back, remove the old settings and their secrets: `SMTP_*` and `NOTIFICATION_WEBHOOK_URL` (notification engine), `AzureOpenAI__Endpoint` and `AzureOpenAI__Deployment` (wherever set; keep `AZURE_CLIENT_ID`), `FLEXERA_COMMUNITY_USERNAME` and `_PASSWORD` (case job). List a container's variables with `az containerapp show -g $rg -n <app> --query "properties.template.containers[0].env[].name" -o tsv`.

## Smoke checks

- [ ] 16. Every app is on `sha-$sha` and `Healthy`; both Flexera jobs show the new image.
- [ ] 17. Sign in to SAMSync, ORBIT and the Admin console, and switch between SAMSync and ORBIT.
- [ ] 18. Open an account (health signals, trend line, contacts), a case and Reports, Case analytics. Generate a Statement of Work PDF.
- [ ] 19. Start the poller and Flexera case jobs once; both succeed. Admin, Connections shows no new failures.
- [ ] 20. Switch to demo mode and back.
- [ ] 21. Admin, Automation: **Weekly Owner Digest** shows Mondays 07:30, and **Test run** lists who would get one without sending. Do not try it with "Run now": that sends to every owner.
- [ ] 22. Sync a Snow Atlas customer (#300, not yet checked on a real tenant). If the computer list has no agent versions, they are read from up to 100 devices, stopping after 60 seconds: check they appear and the card says they are a sample.
- [ ] 23. Record sha, scripts applied, time and who.

## Rollback

Put the images from step 3 back ([runbooks/rollback.md](runbooks/rollback.md)). Database scripts stay: they are forward-only, and 050 cannot be undone. If new-type connections were added, an old Admin console logs a schema warning at start-up. A point-in-time restore ([runbooks/database-restore.md](runbooks/database-restore.md)) is the last resort and loses newer data.

## Changes users will notice

- Many customers flagged **No recent contact** or **Champion at risk** until activity and stakeholder roles are filled in.
- The first escalation run includes every already-quiet case and HOT customer, so owners get one large summary. Warn them, or switch the rule off in Automation until ready.
- Resolved and Closed cases drop out of open lists, counts and summaries.
- ServiceNow changes and new cases are listed under "Outbound to ServiceNow (not sent)"; nothing is sent.
- ORBIT no longer has its own connection screens; health readings come from Admin console connections.
- Closing a dialog with unsaved changes now asks first; tidied pages in SAMSync and ORBIT.
- Automation has a new rule builder: When, If and Then fields, a test run and a history for each rule.
- New weekly digest for account owners, first sent the first Monday 07:30 (UK) after the deploy. It shows in the app; email goes only to people with "Email alerts" on, once an email connection is set up. "Daily morning summary" in notification preferences is now "Weekly digest": anyone who had turned it off gets no digest.
- Snow Atlas agent versions may be a sample of up to 100 devices. Upgrade counts then cover the sample, and that customer weighs less in ORBIT's judgement of the current version.
