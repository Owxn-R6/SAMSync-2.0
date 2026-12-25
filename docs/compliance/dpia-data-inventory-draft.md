# DPIA and data inventory

> **DRAFT for review by data protection / legal.** Not a completed DPIA and not legal advice. It records what the code and repository configuration on `main` suggest on 22 December 2026 (table list checked against `db/` on 24 December); nothing in Azure was queried and no real data was inspected. Issue #282.

## Purpose of processing (to be confirmed)

Internal tools for software asset management account work: customer accounts, contacts, support cases, renewals, consultancy, documents and account health. Users are staff; data subjects are staff and customer contacts. Lawful basis, controller/processor role and whether a DPIA is mandatory are for the privacy team.

## Personal data held

PostgreSQL unless stated. Retention figures are **suggestions to discuss**, not agreed policy.

| Data | Where | Personal data | Suggested retention |
|---|---|---|---|
| Staff users | `shared.users`, `user_preferences` | Name, work email, role, team, ServiceNow user ID, signature file link | While employed, then deactivate; review at 2 years |
| Sign-in | `shared.local_credentials`, `shared.password_links` | Password hashes; hashes of set and reset link tokens | Delete when the account is deactivated |
| Access requests | `shared.access_requests` | Name, email, team, justification | 12 months after decision |
| Customer contacts | `shared.contacts` | Name, email, job role, permission, portal username, last activity, stakeholder role and influence | While the customer is active, plus 2 years |
| Account manager names | `shared.account_managers` (and `shared.accounts`) | Names of account managers, mostly people outside the platform | While a customer that isn't archived uses the name |
| ITXM specialist names | `samsync.account_profiles.itxm_specialist` (listed by the view `samsync.itxm_specialists`) | Names of ITXM specialists, who may not be platform users | While a customer that isn't archived uses the name |
| Contact import log | Inside the healthcheck document (`samsync.documents`, `assessment_metrics_json` key `contactImports`) | None expected: import name, file name, status and record counts only, no contact rows | With the document |
| Cases | `shared.cases` | Contact and assignee links; free text in description and close notes (may hold anything, including sensitive details) | 6 years after closure, or as contracts require |
| Notes, activities, attachments | `shared.timeline_notes`, `samsync.account_activities` (attachments are inside the database) | Free text, names, files | With the parent record |
| Work records | `samsync.consultancy_projects`, `consultancy_tasks`, `calendar_events`, `promise_log`, `account_profiles`, `hot_customer_periods`, `problems`, `problem_cases`, `problem_suggestions` | Staff user links (assignee, consultant, organiser, creator); names of the people invited to a meeting; free text in descriptions, notes and what a project is waiting on | With the parent account or project |
| Admin sign-in handoffs | `shared.impersonation_handoffs` | Admin and target staff user links | Expire after use; delete after 30 days |
| API clients | `shared.api_clients` | Creator's work email | Until the client is removed |
| Documents | `samsync.documents`, `shared.document_snapshots`, `platform.generated_files` | Contact and author names inside content | 6 years for issued finals; 1 year for drafts |
| Staged source records | `shared.connector_records` | Copies of source records (ServiceNow contacts and cases, Flexera cases; possibly device rows from Aternity) | Shortest of any: 90 days after last seen |
| AI summaries | `shared.case_summaries` | Summary of case text | Delete with the case, or 90 days after closure |
| Audit log | `shared.audit_log` | Actor, changed values (may include contact data) | 2 to 6 years |
| Notifications and outbox | `platform.notifications`, `outbox_events`, outbound job tables | Names, case details | 90 days |
| Connector credentials | `platform.connection_secrets` (encrypted) or Key Vault | Service account names, secrets | Until the connection is removed |
| Application logs | Log Analytics | May contain identifiers and error text | 30 days is configured in `infra/main.bicep` |
| Database backups | PostgreSQL point-in-time restore | Everything above | 7 days configured; geo-redundant backup off |
| Demo database | Separate database | Intended to be made-up only | Not applicable |

`samsync.contact_imports` and `samsync.staging_contacts` were never used; `db/061` drops them (and keeps any that still has rows, with a NOTICE in the apply-db output).

Snow Atlas readings are designed to keep counts, Extender and connector names and agent versions only, not device names or users. Microsoft 365 data is planned as live read only; no connector for it is built.

**Retention (issue #580):** a nightly job anonymises or deletes data past the proposed schedule, with Admin actions to export or anonymise one person or a whole account and a legal hold per account. Every data set is switched off until legal confirms the periods. See [docs/data-retention.md](../data-retention.md).

## Where data is processed

| Supplier / processor | What it receives | Region | To confirm |
|---|---|---|---|
| Microsoft Azure (Container Apps, PostgreSQL, Storage, Log Analytics, Key Vault) | All application data and logs | North Europe (development environment) | Agreement, production region, backup region |
| Azure OpenAI | Case text and notes for cases being summarised, if switched on | Development setup uses **Sweden Central** | Approval, region, abuse-monitoring retention (#141) |
| GitHub | Source code, CI and container images. No customer data intended. The repository is public | Outside this design | That fixtures, issues and logs hold no personal data; move to the corporate organisation |
| ServiceNow | Source of accounts, contacts and cases (read). Nothing is written back today | Per instance | Permitted use, agreement |
| Flexera (One, Snow Atlas, Community, docs) | Source of inventory, health and support cases. Sign-in credentials are sent to it | Per tenant | Terms permit automated access, including the Community sign-in job |
| Xensam, Riverbed Aternity | Sign-in checks or device health reads, if connected | Per tenant | Agreement before connecting |
| Email server; Teams or Slack webhook | Notification text, which can include customer and case details | Depends on the service chosen | Which service; what alerts may contain |

Data residency intent in the repository is North Europe. It is not yet confirmed for production, and the AI service differs.

## Risks to assess

| Risk | In place today | Gap |
|---|---|---|
| Unauthorised access | Role-based permissions enforced by the APIs; audit log | SSO, network restrictions and private database access are deferred to the production phase |
| Free-text fields holding sensitive data | None specific | User guidance; decide what may be recorded |
| Over-collection from connectors | Field selection per dataset | Where no selected field matches, some adapters keep the whole record; review staged data |
| Keeping data too long | Retention job and anonymise actions, all off ([data-retention.md](../data-retention.md)) | Legal to confirm the periods; switch them on |
| AI output wrong or over-shared | Off unless enabled; daily limit; advisory only | Sign-off, evaluation, user guidance |
| Credential exposure | Encrypted or Key Vault, never read back | Rotation owners and schedule |
| Access and erasure requests | Admin export (JSON) and anonymise per contact, staff user or account, audited | Write the request procedure (who asks, who approves, response time) |

## Open questions

1. Is a DPIA required, who completes it and who approves it?
2. Who is controller and who is processor for customer contact and case data?
3. Which retention periods apply per row above, and who owns deletion?
4. Is North Europe acceptable for production, and is Sweden Central acceptable for AI processing?
5. Which processor agreements and terms of use are already in place for each platform?
6. How are access, correction and erasure requests handled, including in backups and staged records?
7. Do contacts need to be told their details are held here (privacy notice)?
8. Does stakeholder role and influence, or AI summarisation, count as profiling needing extra assessment?
9. What may email and chat alerts contain?
10. Are marketing or unsubscribe rules relevant to the planned contact mailer (#138)?
11. How will Power Platform migration extracts be stored and destroyed (#139)?
12. Who classifies the data and signs off security, and against which criteria?
