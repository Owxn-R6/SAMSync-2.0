# Mailing list (issue #138)

Admins pick customer contacts in Sync (Governance > Mailing list) and copy a BCC list to send from their own mail client. **Sync never sends, queues or schedules these emails.**

## How it works

- **Who.** Admins only (`MailingListsExport` policy). API clients can't use it.
- **The list.** Active contacts on active customers, filtered by name, email or customer, optionally lead contacts only. One entry per address. Left out, with the reason shown and no address: unsubscribed, no email, an invalid email, or the same address as another contact on the list. Retired customers are left out.
- **The export.** "Get the BCC list" gives the addresses (`;`-separated) and one unsubscribe link for the message. Paste the addresses into BCC, never To or Cc. At most 1,000 people per export and 10 exports per Admin per hour. Every export is in the audit log (`MailingListExported`) with who made it, the filter and the contacts on it.
- **Unsubscribe.** The link opens `/unsubscribe` on Sync's own address (`SAMSYNC_SITE_URL`); no sign-in. The recipient types the address the message went to. If it was on that export, it's added to `shared.contact_suppressions` (db/114) at once and left out of every later list, for every contact with that address. The page gives the same answer either way, so it never says whether an address is known. Each opt-out is in the audit log (`ContactUnsubscribed`).
- **The link.** Signed with `AUTH_SIGNING_KEY` (HMAC, purpose `unsubscribe`) and names the export. It doesn't expire, because a sent email can be opened any time. Changing `AUTH_SIGNING_KEY` stops old links working.
- **Demo mode.** Lists come from the demo data. A link made in demo mode opts nobody out of the real lists.

## Before release

- Customers must be able to reach Sync's `/unsubscribe` page and `/api/unsubscribe`. Check this if Sync is ever put behind IP restrictions.
- Check the consent, unsubscribe and retention rules against the privacy and electronic-marketing law that applies. There is no way back in once someone unsubscribes, and opt-outs are never deleted.
