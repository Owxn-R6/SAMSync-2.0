# Connections onboarding and validation checklist

Issue #283. Written from the code on `main` on 29 December 2026. **No platform below has been validated against a real tenant from this checklist**: vendor-side role names and API paths marked "check" must be confirmed with the platform owner.

Connections are added, edited and tested in **one place only: Admin console, Connections**. Do not add connection forms to SAMSync or ORBIT, and do not put credentials in the repository, tickets or chat. Keep filled-in owner and account names in private notes: this repository is public.

## For every platform

- [ ] Business owner named, and a date to review or rotate the credential.
- [ ] Service account (not a person's), with the least access that works.
- [ ] Vendor terms allow this use (see the [data inventory](../compliance/dpia-data-inventory-draft.md)).
- [ ] Added in a **test** environment, against a test instance. Use **Test before saving**, then **Test**.
- [ ] Where data is read: dataset added with a narrow filter, **Poll Now**, record counts and field mapping checked with the owner.
- [ ] Stored records checked for personal data you did not expect (`shared.connector_records`).
- [ ] Only then left switched on. Write-back needs separate approval.
- [ ] Disable step known: **Switch off** on the connection. An added connection that is switched off turns the feature off; it does not fall back to old environment settings.

### How to add one

Connections, pick the vendor, pick the platform, add a connection. Fill in the name, the customer (or "Shared"), the address or region, and the sign-in. Saved secrets cannot be read back. Editing a sign-in replaces the whole saved one, so fill in every box. **Advanced** holds token address, scope, rate limit and extra settings (not shown for Snow Atlas).

A good result is a green **Working** state. It only proves what the "Test proves" line says. **Test all** checks every switched-on connection.

### Turning data on

A dataset is polled only while its connection is switched on **and** the dataset is enabled. To stop: **Switch off** the connection, or disable the dataset.

### Common failures

| Seen | Likely cause and action |
|---|---|
| "That address isn't allowed" / blocked | Only HTTPS is allowed (`smtp://` for email). Private or internal hosts must be listed in `CONNECTOR_ALLOWED_PRIVATE_HOSTS` on the automation engine, after review. Redirects are not followed |
| 401 or 403 | Wrong or expired credential, missing role or scope, or the vendor restricts source addresses |
| 404 | Wrong base address or region, or the API path differs on that version |
| 429 or timeouts | Lower the requests per minute (Advanced); poll less often |
| Sign-in cannot be decrypted | Services have different encryption keys: [key-rotation.md](key-rotation.md) |
| Stops after repeated failures | After 5 failures in a row polling pauses. Fix the cause, then **Try again** |

See also [connector-failure.md](connector-failure.md).

## Snow Atlas

- **Reads and writes:** reads computer, agent, application, connector and container health counts (no device or user names), and licences as account products if enabled. Writes one health reading to `orbit.platform_checks`; ORBIT scores it.
- **Set up in:** Connections, Flexera, Snow Atlas. One connection per customer.
- **Credential and least access:** region, tenant ID (Snow Atlas, Settings, Tenant), and an application registration's client ID and secret (Settings, Application registrations, New). Read permissions only: `sam.computer.r`, `appmanagement.clients.r`, `id.applications.r`, `saas.connectors.r`, `sam.containers.health.r`, plus `sam.license.r` for licences.
- **Read-only test:**
    - [ ] **Test** signs in and tries each read, step by step. Good: "Everything the health score needs is there." A partial result still connects; the step shows the missing permission.
    - [ ] Compare the preview counts, Extenders, connectors and agent versions with what the owner sees in Snow Atlas.
    - [ ] Add the `technical_health` dataset (the only one), **Poll Now**, and check the reading in ORBIT.
- **Turn on:** real tenants are refused until `SNOW_ATLAS_REAL_TENANTS=true` is on the automation engine (Bicep parameter `snowAtlasRealTenants`, default off). This is the switch for real connections; review it after security sign-off (#92). **`infra/env/dev.bicepparam` already sets it to true**, so the review must cover dev. The made-up region works without it. Licences also need `SNOW_ATLAS_LICENCES_ENABLED=true` (address not confirmed, #435). Then enable the connection and dataset.
- **Write-back:** none. Nothing is sent to the vendor.
- **Business owner:** ____
- **Service account:** ____

## SLM / SPE (Snow License Manager)

- **Reads and writes:** reads customers, computers, users, applications and licences. Keeps counts, scan dates, OS and agent versions; never device names or usernames. Writes `orbit.platform_checks`, `orbit.account_metrics_daily`, `device_count` when empty, customer identifiers, and licences if enabled.
- **Set up in:** Connections, Flexera, SLM / SPE.
- **Credential and least access:** server address (HTTPS), and an SLM account with the **API Users** role (HTTP Basic; client credentials or token also work). Optional Customer ID (CID): leave blank on Dedicated SLM; on Shared SPE tick **SPE, shared by several customers**.
- **Read-only test:**
    - [ ] **Test** runs six reads (sign in, customers, devices and scans, users, applications, licences) and shows a **What it read** preview.
    - [ ] Compare customer, device, user, application and licence counts, agent versions and OS families with the SLM console.
    - [ ] Add `customers`, then `technical_health`; **Poll Now**. Check each customer matched the right account.
    - [ ] Optional probe on the SLM box (prints counts and property names only): `.\scripts\Test-SnowSlmApi.ps1 -BaseUrl "https://slm.example.local" -DumpSampleSchema`.
- **Turn on:** enable the connection and dataset. Settings: reporting window (`7`, `14` or `30` days), check-in target (default `70%`), **Read licences into account products** (`readLicences`). Endpoint path overrides are under Advanced. An on-premises server needs a network route from Azure and a host entry in `CONNECTOR_ALLOWED_PRIVATE_HOSTS` on the automation engine.
- **Write-back:** none. Nothing is sent to the vendor.
- **Business owner:** ____
- **Service account:** ____

## Flexera One (inventory) and IT Visibility

- **Reads and writes:** reads an inventory summary (organisation, device and active counts). Writes `orbit.account_metrics_daily` and the Flexera customer ID. IT Visibility is the same connection: add it once.
- **Set up in:** Connections, Flexera, Flexera One (or IT Visibility).
- **Credential and least access:** region, organisation ID (the number after `/orgs/`), and a service account's client ID and secret, or a token. Give it read access to inventory only (check the role name).
- **Read-only test:**
    - [ ] **Test** proves an authenticated `GET /api/v1/inventory` succeeds. **Check** this path against the current Flexera API; override it with `{"testPath": "...", "endpointPath": "..."}` in extra settings.
    - [ ] Add `inventory_summary`, **Poll Now**, and compare device and active counts with Flexera One.
- **Turn on:** enable the connection and dataset.
- **Write-back:** none. Nothing is sent to the vendor.
- **Business owner:** ____
- **Service account:** ____

## Flexera CCO

- **Reads and writes:** signs in only. **Nothing is read yet.**
- **Set up in:** Connections, Flexera, CCO.
- **Credential and least access:** region, organisation ID, and a service account's client ID and secret, read-only.
- **Read-only test:**
    - [ ] **Test** proves the sign-in only. There are no counts or mappings to check.
- **Turn on:** no data switch. Leave it off until something reads from CCO.
- **Write-back:** none.
- **Business owner:** ____
- **Service account:** ____

## Flexera Support cases

- **Reads and writes:** the case job signs in to the Flexera Community, reads cases (number, subject, status, product, account, contact name, description, dates) and sends them into `shared.cases`.
- **Set up in:** Connections, Flexera, Support cases.
- **Credential and least access:** a Flexera Community **service** account that can see only the cases needed. The job gets the sign-in from the automation engine with its own key (`FLEXERA_JOB_KEY`); it needs no database access or encryption key.
- **Read-only test:**
    - [ ] **Test** proves the Community site answers. **It does not check the sign-in.**
    - [ ] In a test environment, start `job-flexera-cases-<env>` and check it succeeds.
    - [ ] Compare the case count, and a few cases' status and customer, with the Community site.
- **Turn on:** enable the connection; the job runs every 30 minutes where Flexera jobs are deployed (`enableFlexeraJobs`). A changed sign-in page or a multi-factor prompt stops it. Confirm the terms of use permit this.
- **Write-back:** none.
- **Business owner:** ____
- **Service account:** ____

## Flexera release notes

- **Reads and writes:** reads public pages on docs.flexera.com into `vendor_release_notes`.
- **Set up in:** Connections, Flexera, Release notes.
- **Credential and least access:** none. No sign-in.
- **Read-only test:**
    - [ ] **Test** reads the public sitemap.
    - [ ] Start `job-flexera-release-notes-<env>`, check it succeeds, and compare a few products and pages with the site.
- **Turn on:** enable the connection; the daily job does the reading. Confirm permitted use.
- **Write-back:** none.
- **Business owner:** ____
- **Service account:** ____

## Xensam

- **Reads and writes:** signs in only. **Nothing is read yet.**
- **Set up in:** Connections, Xensam. One connection per customer.
- **Credential and least access:** API address, API account email and password, and its API key, read-only. Xensam may need to allow our outbound address.
- **Read-only test:**
    - [ ] **Test** proves the sign-in returns a session. The sign-in path and key header were not taken from Xensam's own guide: check them on the first real account. There are no counts to check.
- **Turn on:** no data switch. Leave it off until something reads from Xensam.
- **Write-back:** none.
- **Business owner:** ____
- **Service account:** ____

## Riverbed Aternity DEX

- **Reads and writes:** reads device rows and writes device totals (total, active, stale) and signals to `orbit.platform_checks`, `orbit.account_metrics_daily` and `orbit.signals`.
- **Set up in:** Connections, Riverbed Aternity DEX.
- **Credential and least access:** OData address for your region, and an account with the **OData REST API** role only (with single sign-on, its REST API password), or client credentials or a token.
- **Read-only test:**
    - [ ] **Test** proves `GET /aternity.odata/v2/DEVICES?$top=1` succeeds.
    - [ ] Add `device_health` with a narrow filter, **Poll Now**, and compare total, active and stale devices with Aternity.
    - [ ] Check the stored records: if none of the selected fields is in a row, the whole row is stored, which may include user or device names.
- **Turn on:** enable the connection and dataset.
- **Write-back:** none. Nothing is sent to the vendor.
- **Business owner:** ____
- **Service account:** ____

## ServiceNow

- **Reads and writes:** reads `customer_account`, `customer_contact` and `sn_customerservice_case` into `shared.accounts`, `shared.contacts` and `shared.cases`. **Test** reads one `sys_user` row.
- **Set up in:** Connections, ServiceNow.
- **Credential and least access:** instance address, and an OAuth app used as **Sign in as a user** or **Client ID and secret** (username and password also works). For "Sign in as a user", register the Admin console's address (with trailing `/`) as the redirect URL, save, then press **Sign in**. Read access only, on those four tables (check the role names with the ServiceNow team).
- **Read-only test:**
    - [ ] **Read only. Never send, create or change anything in ServiceNow while testing**, and never turn on automatic raising for a test.
    - [ ] **Test** proves one `sys_user` row can be read. It does **not** prove the three data tables can.
    - [ ] Add `accounts`, then `contacts`, then `cases`, for **one account** only, cases **Inbound (read only)**. On a production instance follow [the safe read-only test](../../db/ops/README.md#safe-read-only-test-against-a-production-servicenow).
    - [ ] Compare counts of accounts, contacts and cases with the same filter in ServiceNow; check case numbers, customer, contact, assignee, priority and state.
    - [ ] **Fill in from ServiceNow** (under **Outbound queue and test logs**) adds the priority and state codes found in the cases read. Check them, then save (saved in the console only).
- **Turn on:** enable the connection and datasets.
- **Write-back:** switched off in code; changes and new cases are listed as **not sent** (#21). Turning it on needs a code change and separate approval. Automatic raising is off by default; it only fills the not sent list (needs `db/069`; **Stop automatic raising** ends it).
- **Business owner:** ____
- **Service account:** ____

## Email (SMTP)

- **Reads and writes:** sends notification and account emails. Reads nothing.
- **Set up in:** Connections, Email, alerts and AI, Email.
- **Credential and least access:** `smtp://host:port`, a From address, and a mailbox allowed only to send as that address (none if the server needs none).
- **Read-only test:**
    - [ ] **Test** proves the server answers and sends nothing. **The sign-in is only checked when an email is sent**, so trigger one test notification to yourself.
    - [ ] Check STARTTLS is offered, the email arrives and is not marked as spam. Sender domain records are IT's to confirm.
- **Turn on:** enable the connection.
- **Write-back:** sends email out (that is its job).
- **Business owner:** ____
- **Service account:** ____

## Chat alerts (Teams or Slack webhook)

- **Reads and writes:** posts notification messages. Reads nothing.
- **Set up in:** Connections, Email, alerts and AI, Chat alerts.
- **Credential and least access:** the incoming webhook address for one channel. All of it is a secret.
- **Read-only test:**
    - [ ] **Not read only:** **Test** posts "Sync test message". Use a test channel.
- **Turn on:** enable the connection.
- **Write-back:** sends messages out (that is its job).
- **Business owner:** ____
- **Service account:** ____

## Outgoing webhook

- **Reads and writes:** automation rules post the rule name, record type and IDs, and the rule's message to an outside system. Reads nothing.
- **Set up in:** Connections, Email, alerts and AI, Outgoing webhook.
- **Credential and least access:** an HTTPS address and a signing secret, both secret. The receiver checks the signature. ServiceNow addresses are refused.
- **Read-only test:**
    - [ ] **Not read only:** **Test** sends a signed test call. Use a test receiver.
    - [ ] Check the receiver verifies `X-SAMSync-Signature`. Run the rule as a dry run first.
- **Turn on:** enable the connection and a rule that uses it.
- **Write-back:** sends calls out; get the receiving system owner's approval.
- **Business owner:** ____
- **Service account:** ____

## Azure OpenAI

- **Reads and writes:** sends a case's short description, description and notes to the model and stores the summary.
- **Set up in:** Connections, Email, alerts and AI, Azure OpenAI.
- **Credential and least access:** endpoint (`https://<name>.openai.azure.com` or other Azure AI host) and deployment name. No key: give the automation engine's managed identity only the **Cognitive Services OpenAI User** role on the resource.
- **Read-only test:**
    - [ ] **Test** proves the endpoint answers, nothing more.
    - [ ] With made-up data, summarise one case to check the role and deployment, and read the summary against the case.
- **Turn on:** after region and data protection sign-off (#141), enable the connection, then set **AI case summaries** in the Admin console to Manual or Automatic (default Off).
- **Write-back:** none to a source system; summaries are stored in SAMSync only.
- **Business owner:** ____
- **Service account:** ____

## Windows Service Monitor

- **Reads and writes:** an agent on a customer or vendor server sends CPU, RAM, disk, Windows service states, watched folder counts and optional SQL database state **into** SAMSync (`POST /api/servers/heartbeat`). It changes nothing on the server it watches.
- **Set up in:** Connections, Server monitor (download). Then in Sync, Estate health, open the server and choose **Monitor setup file**, and give that file to the installer (or **Import setup file** in the Configurator). Delete the file afterwards: it holds a secret. Install guide: [README](../../backend/Sync.ServiceMonitor/README.md).
- **Credential and least access:** an API client with `servers:heartbeat` only, one per server, made by the setup file and bound to that server. A new file stops the old one; deleting the server removes it. The optional SQL probe needs a login that can connect and see the database state, nothing more. The agent encrypts both secrets on the server.
- **Read-only test:**
    - [ ] Install on a test server and send a test heartbeat from the Configurator.
    - [ ] Check the server shows **OK** under Server monitor, and that services, folders, drives and database states match the server.
- **Turn on:** the Windows service reports every 5 minutes by default. To stop: stop the service and disable the API client ("Monitor for <server>" on **API Access**).
- **Write-back:** none.
- **Business owner:** ____
- **Service account:** ____

## Something else (custom REST)

- **Reads and writes:** reads records from any REST API into `shared.connector_records` (staging only).
- **Set up in:** Connections, Microsoft and other, Something else.
- **Credential and least access:** the API address and a read-only credential. Name the system and owner below, one copy of this section per system.
- **Read-only test:**
    - [ ] **Test** calls `/api/health`, or the path set in extra settings, and warns if records have no ID.
    - [ ] Add `records` with a narrow filter, **Poll Now**, and compare the count; check no unexpected personal data was stored.
- **Turn on:** enable the connection and dataset.
- **Write-back:** none.
- **Business owner:** ____
- **Service account:** ____

## Not connected

**Microsoft 365** can be picked on the Connections page, but nothing in the code calls it yet. Do not add a sign-in until it does (#148).
