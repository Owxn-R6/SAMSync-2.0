# Data retention and anonymising

Issue #580. The schedule below is the one proposed in the compliance pack and chosen by the owner on 25 December 2026. **Legal still has to confirm the periods**, so every data set ships switched **off**.

Anonymising removes everything that identifies a person (names, email addresses, phone numbers, user names, free-text comments, notes and case text, attendee lists, personal values in the audit log) and breaks the link to the person. It keeps the facts that aren't personal (account, dates, scores, counts, hours, status, priority, category, £ values), so reports and trends still work after a customer leaves and asks for their data to be deleted. Rows are deleted only where nothing statistical is left. Anonymising can't be undone.

The code is in one place: `backend/SamSyncOrbit.SharedData/Retention.cs`. The nightly job, the Preview and the manual actions all use it. Schema and grants: `db/140_data_retention.sql`.

## The schedule

| Data | Period (default) | Counted from | What happens |
|---|---|---|---|
| Contacts no longer at the customer | 730 days (2 years) | When the contact was archived | Anonymised: name becomes "Removed contact"; email, job title, portal user name and reports-to are cleared; their survey answers lose comment and link; their name is taken out of the account's attendee lists; their ServiceNow raw copy is emptied; the details in audit rows about them are cleared. The row and its id stay (archived) |
| Contacts of a customer that has left | 2190 days (6 years) | When the account was retired | Every contact of the account anonymised, as above |
| Survey answers | 1095 days (3 years) | The day answered | Comment and link to the contact go; score, type, day and account stay |
| Activities and meeting notes | 2190 days | The activity date | Attendees, linked contacts, follow-up owner and summary go; type, date, account and outcome stay |
| Calendar meetings | 2190 days | The meeting date | Attendees, notes and join link go; title, type, date, status and account stay |
| Cases and case summaries | 2190 days | When the case closed | AI summary and problem-matching data (embeddings) deleted; short description, description, close notes, comments and their attachments become "[removed under retention]"; customer reference and contact go. Number, dates, priority, category, status, account and raised-via stay |
| Platform readings | 395 days (13 months) | The reading date | Daily readings thinned to the last one of each month. Licence positions are kept |
| Staff accounts | 365 days | When the user was deactivated | Anonymised: name becomes "Former staff member", email replaced, sign-in, password links, impersonation links, preferences and sessions removed, their access requests deleted. The user id stays, so history still shows them |
| Access requests | 90 days | When approved or declined | Deleted |
| Time entry notes | 2190 days | The entry date | Note cleared; hours, date, person and account stay |
| Audit log details | 730 days (2 years) | When it happened | The before and after values are stripped; who, what, when and which record stay |
| Audit log rows | 2555 days (7 years) | When it happened | Deleted |
| Import undo data | 30 days | When the import finished or was undone | The saved import (and its Undo) is deleted |
| Expired password and invite links | 30 days | When the link expired | Deleted |

Also:
- **Comment attachments** are stored in the comment itself, so they go with it (cases above). Nothing else stores files for these records yet (#16 moves attachments to Blob storage; that work must delete the blob with its comment).
- **Opt-outs** are kept forever. When the contact is anonymised, the address is kept only as `sha256:` and the SHA-256 of the trimmed, lower-case address. Every opt-out check (mailing lists, the opt-out panel, the unsubscribe page, survey flags) also looks for the hash, so the address stays blocked.
- **Application logs** (Log Analytics, 30 days) and **database backups** (7 days point-in-time) are kept by Azure. A deletion reaches backups when they expire.
- **Legal hold**: an Admin can put an account on legal hold (Sync, account page, Personal data). While it is on, the nightly job and the manual actions leave that account's contacts, answers, activities, meetings, cases, readings and time entries alone.

## How to switch it on

1. Admin console, **Settings**, **Retention** card.
2. Check or change the period for each data set (30 to 3650 days) and press **Save**.
3. Press **Preview**: it shows how many records each data set would change now, on the live database and the demo database, without changing anything.
4. Tick **On** for the data sets legal has confirmed and press **Save**. You are asked to confirm. Every change is audited (`RetentionSettingsChanged`).
5. The **Data Retention** rule runs every night at 02:30 UK on the live database, then the demo database. It shows on the **Scheduled jobs** page with **Run now** and under **Automation**. Each run writes one `RetentionRun` audit row with counts only.

## Manual actions (Admins only)

Each needs a reason and is audited with the reason, never the person's details.

| Where | Action | Audit action |
|---|---|---|
| Sync, account page, contact | **Export data** (JSON of everything held about them) | `PersonalDataExported` |
| Sync, account page, contact | **Anonymise now** | `ContactAnonymised` |
| Sync, account page, Personal data card | **Put on / Take off legal hold** | `LegalHoldChanged` |
| Sync, account page, Personal data card | **Anonymise all people data** (customer left and asked for deletion): contacts, survey answers, activity attendees and notes, meetings, case free text. The account's numbers stay | `AccountPeopleDataAnonymised` |
| Admin console, Users | **Export** a staff user's data | `PersonalDataExported` |
| Admin console, Users | **Anonymise** a staff user. Never yourself, never the last active Admin | `UserAnonymised` |

The Sync actions work on whichever database Sync is showing (live or demo). Anonymising is refused on an account under legal hold.

## Known limits

- A contact or case anonymised in Sync is still in ServiceNow. The connector never writes an anonymised contact's or case's details back, but if the ServiceNow record changes, its new raw copy is stored in `shared.connector_records` again. Erase it in ServiceNow too (Sync never sends anything to ServiceNow).
- "No longer at the customer" is counted from when the contact was archived in Sync; a contact made inactive only in ServiceNow isn't counted until it is archived.
- Snow Atlas raw reads (`orbit.platform_checks`) aren't thinned, because ORBIT's signals point at them. They hold counts and versions, not people.
- A staff member's name typed as free text elsewhere (for example an account manager name) isn't changed.
