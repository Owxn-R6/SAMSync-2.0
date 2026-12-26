# Connections onboarding and validation checklist

Issue #283. Written from the code on `main` on 22 December 2026. **No platform below has been validated against a real tenant from this checklist**: vendor-side role names and API paths marked "check" must be confirmed with the platform owner.

Connections are added, edited and tested in **one place only: Admin console, Connections**. Do not add connection forms to SAMSync or ORBIT, and do not put credentials in the repository, tickets or chat.

## For every platform

- [ ] Business owner named, and a date to review or rotate the credential.
- [ ] Service account (not a person's), with the least access that works.
- [ ] Vendor terms allow this use (see the [data inventory](compliance/dpia-data-inventory-draft.md)).
- [ ] Added in the Admin console against a **test** instance. Use **Test before saving**, then **Test**.
- [ ] Where data is read: dataset added with a narrow filter, **Poll Now**, record counts and field mapping checked with the owner.
- [ ] Stored records checked for personal data you did not expect (`shared.connector_records`).
- [ ] Only then left switched on. Write-back needs separate approval.
- [ ] Disable step known: **Switch off** on the connection. An added connection that is switched off turns the feature off; it does not fall back to old environment settings.

### How to add one

Connections, pick the vendor, pick the platform, add a connection. Fill in the name, the customer (or "Shared"), the address or region, and the sign-in. Saved secrets cannot be read back. Editing a sign-in replaces the whole saved one, so fill in every box. **Advanced** holds token address, scope, rate limit and extra settings (not shown for Snow Atlas).

A good result is a green **Working** state. It only proves what the "Test proves" line says. **Test all** checks every switched-on connection.

### Common failures

| Seen | Likely cause and action |
|---|---|
| "That address isn't allowed" / blocked | Only HTTPS is allowed (`smtp://` for email). Private or internal hosts must be listed in `CONNECTOR_ALLOWED_PRIVATE_HOSTS` on the automation engine, after review. Redirects are not followed |
| 401 or 403 | Wrong or expired credential, missing role or scope, or the vendor restricts source addresses |
| 404 | Wrong base address or region, or the API path differs on that version |
| 429 or timeouts | Lower the requests per minute (Advanced); poll less often |
| Sign-in cannot be decrypted | Services have different encryption keys: [runbooks/key-rotation.md](runbooks/key-rotation.md) |
| Stops after repeated failures | After 5 failures in a row polling pauses. Fix the cause, then **Try again** |

See also [runbooks/connector-failure.md](runbooks/connector-failure.md).

## Snow Atlas

- **Needs:** region, tenant ID (Snow Atlas, Settings, Tenant), and an application registration's client ID and secret (Settings, Application registrations, New). One connection per customer.
- **Read permissions:** `sam.computer.r`, `appmanagement.clients.r`, `id.applications.r`, `saas.connectors.r`, `sam.containers.health.r`, and `sam.license.r` for licences as account products (only read when `SNOW_ATLAS_LICENCES_ENABLED=true`).
- **Test proves:** sign-in and each read, step by step, plus a preview of counts, Extenders, connectors and agent versions.
- **Good:** "Everything the health score needs is there." A partial result still connects; the step shows the missing permission.
- **Dataset:** `technical_health` (the only one).
- **Gate:** real tenants are refused until `SNOW_ATLAS_REAL_TENANTS=true` is set on the automation engine, after security sign-off. The made-up region works without it.

## SLM / SPE (Snow License Manager)

- **Needs:** server address (HTTPS), username and password of an SLM account with the **API Users** role (HTTP Basic; OAuth client credentials or bearer token also supported). Optional **Customer ID (CID)** — leave blank on Dedicated SLM to auto-detect, or on Shared SPE to poll every customer (tick **SPE, shared by several customers**).
- **Test proves:** runs 6 steps — Sign in, Customers, Devices and scans, Users, Applications, and Licences — using `$format=json` and `Accept: application/json`, then shows a read-only **What it read** preview of counts, agent versions, OS families, and licences (never device names or usernames).
- **Settings:** reporting window (`7`, `14`, or `30` days, default `7`), check-in target (`1`–`100%`, default `70%`), and optional **Read licences into account products** (`readLicences`). Endpoint path overrides (`customersPath`, `computersPath`, `usersPath`, `applicationsPath`, `licensesPath`) and `useFormatQuery` are available under Advanced → Extra settings (JSON).
- **Datasets:** `technical_health` (canonical reading stored in `orbit.platform_checks` with `status = Unknown` so ORBIT scores it; also updates `orbit.account_metrics_daily` and fills `device_count` when empty), `customers` (server/customer discovery).
- **Watch:** an on-premises or demo SLM server needs a network route from Azure and a private-host entry in `CONNECTOR_ALLOWED_PRIVATE_HOSTS` on the automation engine.
- **Demo-box probe script:** run `.\scripts\Test-SnowSlmApi.ps1 -BaseUrl "https://slm.example.local" -DumpSampleSchema` (read-only; prompts for credentials, prints counts + JSON property names only with no PII).

## Flexera One (inventory), ITV

- **Needs:** region (Europe, North America, Asia Pacific), organisation ID (the number after `/orgs/`), and a service account's client ID and secret, or a token.
- **Test proves:** an authenticated `GET /api/v1/inventory` succeeds. **Check** this path against the current Flexera API; override it with `{"testPath": "...", "endpointPath": "..."}` in extra settings.
- **Dataset:** `inventory_summary`.

## Flexera CCO

- **Needs:** region, organisation ID, service account client ID and secret.
- **Test proves:** the sign-in only. **Nothing is read from CCO yet.**

## Xensam

- **Needs:** API address, API account email and password, and its API key. One connection per customer. Xensam may need to allow our outbound address.
- **Test proves:** the sign-in returns a session. **Nothing is read yet.** The sign-in path and key header were not taken from Xensam's own guide: check them on the first real account.

## Riverbed Aternity DEX

- **Needs:** OData address for your region, an account with the **OData REST API** role (with single sign-on, use its REST API password), or client credentials or a token. Optional account name.
- **Test proves:** `GET /aternity.odata/v2/DEVICES?$top=1` succeeds.
- **Dataset:** `device_health`.
- **Watch:** this reads device rows. If none of the selected fields is in a row, the whole row is stored, which may include user or device names. Check the stored records before enabling.

## ServiceNow

- **Needs:** instance address, and an OAuth app (client ID and secret) used either as **Sign in as a user** or **Client ID and secret**; username and password also works. For "Sign in as a user", register the Admin console's address (with trailing `/`) as the redirect URL, save, then press **Sign in**.
- **Access:** read on `sys_user` (used by Test), `customer_account`, `customer_contact` and `sn_customerservice_case` (check the role names with the ServiceNow team).
- **Test proves:** one `sys_user` row can be read. It does **not** prove the three data tables can.
- **Datasets:** `accounts`, then `contacts`, then `cases`. Start with one account only; follow [the safe read-only test](../db/ops/README.md#safe-read-only-test-against-a-production-servicenow) if the instance is production.
- **Write-back:** switched off in code. Changes and new cases are listed as **not sent** (#21).
- **Automatic raising:** off by default. Under the connection, choose the customers, the problems and the daily limits, then **Turn on**. ORBIT then adds new problems to the not sent list by itself; **Stop automatic raising** ends it at once. Only problems found after it was switched on count (needs `db/069`). ORBIT raises at most one case by itself each time a problem turns up, in nobody's name, and leaves these in Ready to raise for a person:
    - everything in a customer's first reading, so adding a customer never raises cases
    - every problem of a customer with an open case of their own, because it may be about the same thing
    - one that already has a request or an open case, or that a daily limit holds back
    - a customer with no ServiceNow ID, no reading in the last 2 days, or the same name as another
- **Codes:** under **Outbound queue and test logs**, **Fill in from ServiceNow** adds the priority and state codes found in the cases already brought in. Check them, then save.

## Email (SMTP)

- **Needs:** `smtp://host:port` and a From address; username and password unless the server needs none.
- **Test proves:** the server answers. **The sign-in is only checked when an email is sent**, so trigger one test notification to yourself.
- **Good:** STARTTLS offered; the email arrives and is not marked as spam. Sender domain records are IT's to confirm.

## Chat alerts (Teams or Slack webhook)

- **Needs:** the incoming webhook address. All of it is a secret.
- **Test proves:** a "Sync test message" appears in the channel. Test posts for real, so pick the channel first.

## Azure OpenAI

- **Needs:** endpoint (`https://<name>.openai.azure.com` or other Azure AI host) and deployment name. No key: give the automation engine's managed identity the **Cognitive Services OpenAI User** role on the resource.
- **Test proves:** the endpoint answers, nothing more. Summarise one approved case to check the role and deployment.
- **Before enabling:** region and data protection sign-off (#141).

## Flexera Support cases

- **Needs:** a Flexera Community **service** account, username and password, on the Support cases connection. The case job also needs the database and the same connector encryption key as the Admin console.
- **Test proves:** the Community site answers. **It does not check the sign-in.** Start `job-flexera-cases-<env>` and check it succeeds and the cases appear.
- **Watch:** the job signs in with a headless browser, so a changed sign-in page or multi-factor prompt stops it. Confirm the terms of use permit this.

## Flexera release notes

No sign-in. **Test** reads the public sitemap; the daily job `job-flexera-release-notes-<env>` does the reading. Confirm permitted use.
