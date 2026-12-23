# Production readiness plan: SAMSync 2.0 and ORBIT

Written 22 December 2026 from the repository and open issues. Nothing in Azure was queried, so check live state before acting on it. This repository is public: addresses, names, ranges and security detail belong in private notes.

## Where things stand

- One environment exists: a development environment on Azure Container Apps in North Europe (`rg-samsync-orbit-dev-eu`).
- Deploys are run by hand. Merged work can be ahead of what is deployed (see #216 for the current deploy steps).
- ORBIT in Azure holds made-up data only, and real Snow Atlas connections are switched off in code until the security sign-off.
- Deferred to the production phase: SSO, IP restrictions, private networking, Power Platform data migration and Microsoft 365 integration. Connections are configured in the Admin console; test connections are still to be sourced. Enterprise licences and funding are pending.

## Phases and owners

"Owner" is the product owner, "Dev" is the development team, "IT" is the corporate Azure and identity team. Put names against these in private notes.

| Phase | What | Owner | Blocked by |
|---|---|---|---|
| A | Deployment path (section 1), CI gates (6), health and runbooks (7) | Dev | Nothing. Start now |
| B | Test environment on the corporate subscription (2) | IT, Dev | Funding, subscription, landing zone |
| C | Security and identity (3), compliance (8) | IT, Security, Privacy, Dev | App registration, network design, sign-off |
| D | Connections (5) and migration rehearsals (4) | Platform owners, Dev | Test credentials, B, C |
| E | Production build, go-live and cutover (9) | Owner, all | A to D |

## 1. One repeatable deployment path (#280, #39)

### What exists

- `infra/main.bicep` already describes most of the platform: apps including ORBIT and the Admin console (n8n has been removed), identities, PostgreSQL with live and demo databases, Storage, the connector poller and Flexera jobs, the PDF renderer, Log Analytics and monitoring (`monitoring.bicep`), and optional Key Vault. (The unused Application Insights, ACR and Service Bus were removed from Bicep in #351; add them back when the plan below needs them.)
- `infra/env/dev|test|prod.bicepparam`, used by `infra/deploy.ps1`, the only deploy path. The old `dev-free` and `enterprise` profiles were deleted (#352).
- Imperative scripts beside Bicep: `deploy-orbit-dev`, `add-flexera-cases-job-dev`, `add-flexera-release-notes-job-dev`, `add-ai-summaries-dev`, `set-work-hours-dev`, `rollback-dev` (all `.ps1`).
- `db/apply-db.ps1` applies numbered scripts and records them in `public.schema_migrations`.

### Duplicated, hard-coded or drifting

The old `deploy-dev.ps1` (deleted in #352) had these problems. From reading the code:

- Unless the operator has set them by hand, the parameter file passes an empty sign-in signing key and connector encryption key, and Bicep then omits those settings.
- The parameter file uses a different region and the script a different default resource group from the live environment.
- Images are `:latest`, and settings added later by scripts or by hand are not in Bicep.

Also:

- ORBIT: Bicep and a script.
- Flexera jobs and the AI account exist only in scripts.
- Default resource group differs between scripts. Registry owner, a database server name and an AI account name are hard-coded.
- Imperative scripts set `ASPNETCORE_ENVIRONMENT=Development`.
- Scripts copy secrets from one running app to another, so the running app is the only source of truth.
- `rollback-dev.ps1` covers the four SAMSync apps only.
- Migrations are a manual step; `apply-db.ps1` has its own hand-kept file list and defaults to the dev database name.

### Target shape

```
infra/main.bicep              one entry point, modules per area (network, data, apps, jobs, monitoring)
infra/env/dev.bicepparam      sizes, flags, names, region. No secrets
infra/env/test.bicepparam
infra/env/prod.bicepparam
infra/deploy.ps1 -Environment <env> -ImageTag <sha> [-WhatIfOnly]
.github/workflows/deploy.yml  same steps, GitHub Environments with approval for test and prod
```

Steps, stopping at the first failure:

1. Check the images for the tag exist; record the digests.
2. `what-if`, reviewed before prod.
3. Infrastructure, with secrets as Key Vault references.
4. Database backup point noted, then migrations as a job inside the environment (needed once the database is private).
5. Apps and jobs updated to the pinned digests.
6. Smoke tests: health of every app, sign-in page loads, one authenticated read per API, poller job succeeds.
7. On failure, redeploy the previous digests with the same command. Record what is live.

Order of work: bring every live setting into `dev.bicepparam` and compare with `what-if` until there are no unexplained changes; add jobs and AI; add the workflow; create test from the same code; retire the old scripts.

## 2. Production environment

| Area | Plan | Decide or confirm |
|---|---|---|
| Subscription | Corporate subscription; separate resource groups (ideally subscriptions) for test and prod | IT |
| Naming | `<type>-samsyncorbit-<env>[-<suffix>]`, plus tags for owner, environment and cost centre. `main.bicep` allows `stg`; rename to `test` | Corporate standard |
| Region | UK or North Europe; paired region for backups. AI model availability and quota may differ by region | Residency |
| Secrets | Key Vault with purge protection; apps read by managed identity | |
| Identities | One user-assigned identity per app and job, least-privilege role assignments | |
| Registry | ACR with identity pull, replacing GHCR tokens | Cost |
| Network | VNet-integrated Container Apps, private endpoints and DNS (#36) | Landing zone ranges and DNS policy |
| PostgreSQL | General Purpose, zone-redundant HA, at least 14 days point-in-time restore, geo backup, identity authentication and per-service roles (#37, #11) | HA cost |
| Demo database | Not deployed in prod; keep demo data in dev and test | Owner |
| Blob | Attachments move out of the database (#16); zone-redundant, soft delete and versioning, no public access | Retention |
| Scale | At least one replica for user-facing apps and engines. ORBIT is limited to one replica today (#23, #24) | Availability target |
| Service Bus | Leave off: the code does not use it yet | |
| Monitoring | Application Insights, existing alerts plus availability tests; raise the log cap and retention | Who receives alerts |
| Budgets | Budget with alerts per environment, in Bicep | Monthly limit |
| n8n | Leave out unless #31 says otherwise | #31 |

## 3. Security and identity

- Entra ID SSO and managed identity between services (#40). Plan how existing accounts map to Entra users, and a break-glass route.
- Front door and access: corporate IP restriction or private ingress for every user-facing app, including the Admin console; decide whether a web application firewall is required.
- Database: no public access, no shared admin login for apps (#37, #11).
- Secrets: new values for prod, never copied from dev; rotation schedule and owner; a safe copy of keys whose loss means re-entering credentials.
- Repository: decide when it returns to private and moves to the corporate organisation. Check first that Actions minutes, code scanning and image pulls still work on the plan. Treat anything already published as public.
- Protect `main`: required checks and review.
- Independent security review or penetration test, and the Softcat security sign-off and dependency scan noted in `orbit/AZURE.md`.
- Open items are tracked in private notes and security advisories (#18).

## 4. Data migration from Power Platform (#139)

1. Inventory: entities, volumes, relationships, attachments, owners, exclusions.
2. Field mapping and transformation rules, including users and lookup values. Keep the source IDs for reconciliation and re-runs.
3. A repeatable, idempotent import into an empty database at the current schema. Extracts are kept in access-controlled storage, never in the repository.
4. At least two dry runs in test, timed. Each produces a reconciliation report: counts per entity, orphaned links, key-field sample comparison, attachment presence.
5. Business owners sign off sample records and workflows.
6. Cutover: freeze the source, final extract, import, reconcile, go or no-go. The source stays read-only until acceptance.

Overlap rule to settle first: for each entity, is the source of truth Power Platform history or the live connector (ServiceNow and others)? Import order and matching keys depend on it.

## 5. Connections onboarding (#283)

Per-platform checklist: [connections-onboarding.md](connections-onboarding.md).

For every platform: business owner, service account (not a person's), least-privilege scope, vendor terms checked, credentials entered in the Admin console only, read-only test on a narrow filter, mapping and counts checked, then enable polling. Write-back is a separate approval.

| Platform | Validate | Note |
|---|---|---|
| ServiceNow | Accounts, contacts, cases for one account; case numbers and assignees | Safe test steps in `db/ops/README.md`. Write-back last (#21) |
| Snow Atlas | Estate reads, health score, agent versions | Off in code until sign-off; see #92 |
| Snow License Manager, Aternity | Connector read and mapping | #19 |
| Xensam, CCO | Connector read and mapping | Needs test tenants |
| Flexera Community and release notes | Scheduled jobs succeed | Confirm permitted use; replace any personal sign-in with a service account |
| Azure OpenAI | Summaries for chosen cases only | Residency and DPIA (#141) |
| Notification webhook, email, Microsoft 365 | Delivery | Email and Microsoft 365 are later (#22, #148) |

Each connection has an owner for expiry and rotation, and a disable step in the runbook.

## 6. Release process

- Flow: pull request, required checks, merge, images built once, deploy to test, approval, the same digests to prod.
- CI gates (#39): make CodeQL and Trivy blocking once findings are cleared, add SBOM, and run migrations against an empty and a previous-version PostgreSQL in CI.
- Approvals: GitHub Environment reviewers for prod. Change window agreed with users, outside support hours; emergency path written down.
- Database safety: new numbered scripts only; add-then-remove across two releases so the previous app version still runs; point-in-time restore is the last resort and loses newer data.
- Rollback: previous digests for every app and job. The database is not rolled back.
- Record per release: commit, digests, scripts applied, who approved.

## 7. Operations (#281)

- Health: finish probes and right-sizing (#38), outage handling (#29), availability tests from outside.
- Runbooks: deploy, rollback, restore, secret rotation, connector failure, sign-in outage, incident contacts. Start from the Admin console docs (#145).
- On-call and support: hours, first and second line, alert routing to a shared channel rather than one person.
- DR: proposed starting point for discussion is RPO 1 hour or better and RTO 1 working day. Practise a database and Blob restore before go-live, then at least twice a year.
- Monthly: cost, patching of base images, access review, secret expiry.

## 8. Compliance: questions for the owner and privacy team (#282)

Draft inventory and fuller question list: [compliance/dpia-data-inventory-draft.md](compliance/dpia-data-inventory-draft.md).

- Is a DPIA required (contact data, case text, AI summaries)? Who approves it?
- Retention and deletion periods for contacts, cases, documents, attachments, audit logs, application logs and migration extracts?
- Processor agreements and terms in place for each platform and for AI processing?
- Where must data reside?
- How are access and erasure requests handled?
- Marketing and unsubscribe rules for the contact mailer (#138)?
- Who classifies the data, and does it need an information security assessment?

## 9. Go-live checklist and cutover

Before the go or no-go meeting:

- [ ] Prod and test built from the same code, `what-if` clean
- [ ] SSO and access restrictions verified, including a denied case
- [ ] Security review closed or risks accepted in writing
- [ ] DPIA, retention and agreements signed off
- [ ] Restore test passed; RPO and RTO agreed
- [ ] Alerts reach a named person; runbooks and support rota in place
- [ ] Migration dry run reconciled and signed off
- [ ] Each enabled connection validated
- [ ] Accessibility (#143) and user acceptance done
- [ ] No demo data, test accounts or development settings in prod
- [ ] First admin accounts created; bootstrap settings removed afterwards
- [ ] Licences and budget approved

Cutover:

1. Announce the window; freeze releases.
2. Deploy the approved digests; run smoke tests with connections disabled.
3. Freeze Power Platform to read-only; final extract, import, reconcile.
4. Go or no-go. No-go: reopen Power Platform; nothing in the source has changed.
5. Enable connections one at a time, read-only first; then users.
6. Hypercare with daily review; agree the date Power Platform is retired.

## Decisions needed

1. Funding, subscription and licences, and who in IT owns the landing zone.
2. Region and data residency.
3. Target go-live window, and whether SAMSync goes first with ORBIT later (recommended: SAMSync first).
4. Availability target, RPO, RTO and monthly budget.
5. Access model: private only, corporate IP restriction, or internet with SSO and a firewall.
6. SSO at go-live (recommended: required).
7. When the repository becomes private, and under which organisation.
8. Migration scope, history depth and cutover style (single cutover recommended).
9. Connections required at go-live, and whether any writes back.
10. Support and on-call owners, and release approvers.
11. Security sign-off approver, DPIA and retention owners.
12. Whether AI summaries, n8n and the demo database go to production.
