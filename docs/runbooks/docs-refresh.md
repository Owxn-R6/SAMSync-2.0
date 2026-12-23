# Docs refresh (weekly)

Bring the Admin console Documentation page and the topology docs in line with `main` (issue #433). Run once or twice a week. Facts come from the code, `infra/` and `db/`, never from older docs. Public repository: no secrets, IPs, emails or real customer names.

## Files to update

- `admin-frontend/src/docs/docsData.ts`: release notes, features, roles, topology node details, how the apps talk (`APP_LINKS`), inventory, dev vs prod, schemas, connector mapping, runbook commands, repository map.
- `admin-frontend/src/components/docs/PlatformDiagrams.tsx`: topology, schema and security diagrams (node ids must match `TOPOLOGY_NODES`; `PlatformDiagrams.test.tsx` checks this).
- `admin-frontend/src/pages/DocsPage.tsx`: section text, callouts and the security table.
- `docs/next-deploy-checklist.md`: what is merged but not deployed.
- Any other `docs/*.md` or `infra/README_AZURE_DEV.md` text that names apps, jobs or resources.
- The db script list needs no edit: `virtual:db-scripts` reads every `db/NNN_*.sql` header at build time.

## Steps

1. Fresh clone, branch from `origin/main`.
2. Find what changed since the last refresh:
   ```powershell
   git log --format='%h %ad %s' --date=short -3 -- admin-frontend/src/docs admin-frontend/src/pages/DocsPage.tsx admin-frontend/src/components/docs
   gh pr list --state merged --limit 120 --json number,title,mergedAt
   ```
   Read the body of every PR merged after that date that touches `infra/`, `db/`, `.github/workflows/`, `backend/*/Program.cs`, auth, connectors, automation or ORBIT.
3. Ask the team lead (or the latest deploy record) which sha dev runs. Mark PRs up to it `Released` and later ones `Pending release`. List db scripts added since that sha: `git diff --name-status <deployed-sha> origin/main -- db`.
4. Apps, jobs and resources: every `resource` and `module` in `infra/main.bicep` and `infra/monitoring.bicep`. For each app check name, ingress (`external`, `targetPort`), image parameter, identity, env names, probes, `minReplicas`/`maxReplicas` and scale rules. Compare `env/dev.bicepparam` and `env/prod.bicepparam` (log cap, SKU, `enableKeyVault`, keep-warm). Anything created outside Bicep (for example Azure OpenAI by `infra/add-ai-summaries-dev.ps1`) is labelled so.
5. How apps talk: grep for `_URL` settings and their callers (`grep -rn "NOTIFY_ENGINE_URL\|AUTO_ENGINE_URL\|PDF_RENDERER_URL\|STORAGE_ACCOUNT_URL" backend orbit/src --include=*.cs`), the job commands in `main.bicep`, `UseInternalKey` and `CsrfHeaderMiddleware` in each `Program.cs`, and `AddHostedService` for in-process workers.
6. Schemas: work out the tables per schema from `db/*.sql` in order (`CREATE TABLE`, `DROP TABLE`, including drops inside `DO` blocks such as 061). Update the counts in `DB_SCHEMAS` and the schema diagram together. Check the database login in the `pg-conn` secrets in `main.bicep` before describing role grants as enforced.
7. Connections: platform types from the latest `ck_platform_connections_type` in `db/`, data sets from `ConnectorDatasetCatalog.cs`, sign-in-only adapters in `SignInOnlyConnectorAdapters.cs`.
8. Roles: `backend/SamSync.Api/Auth/AuthorizationPolicies.cs` and `backend/Admin.Api/Auth/AdminPolicies.cs`.
9. ServiceNow: confirm sending is still off (`OutboundSyncProcessor.cs` sets `NotSent`) and say so. Never change that in a docs PR.
10. Workflows: `.github/workflows/*.yml` triggers and schedules; keep `LOCAL_VERIFY_SCRIPT` matching what `samsync-ci.yml` runs.
11. Delete anything that is gone; keep the page's structure and wording style.
12. `cd admin-frontend; npm.cmd ci; npm.cmd run lint; npm.cmd test; npm.cmd run build` (0 lint warnings). Open the Documentation page locally if the diagrams changed and check nothing overlaps.
13. Open a PR that references #433. List what changed and anything that could not be confirmed from the repository (for example what is live in Azure).
