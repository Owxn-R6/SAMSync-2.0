# Account emails (issue #148)

Sync emails people a link to choose their own password. It never emails a password.

| Email | Sent when | Link works for |
|---|---|---|
| Set your password | An Admin adds a user or approves an access request in the admin console, or presses "Email a reset link" for someone who has never signed in | 72 hours |
| Reset your password | Someone uses "Forgot password?" on the Sync or admin console sign-in page, or an Admin presses "Email a reset link" | 1 hour |
| Your request for Sync access | An Admin declines an access request | (no link) |

ORBIT has no forgot-password form of its own: with Sync sign-in, its page points people at Sync's.

## How it's sent

- **Channel.** The email connection in the admin console (Connections, type SMTP), through the notification engine, the same as the rule builder's "Send an email". The engine's `POST /api/account-email` sends one email at once and saves nothing, because the link must exist only in the email. If no connection is switched on there, nothing is sent: the old `SMTP_*` settings are no longer read (issue #28). The engine sends with MailKit and keeps one connection to the server open between emails.
- **Sender.** The connection's "from" address. The owner of the admin console's connections owns it. Don't switch a production sender on before the organisation has approved it.
- **Failures.** The engine tries a busy email server three times (a few seconds apart). Nothing is queued for later, because the link isn't stored. Every send is in the audit log (`PasswordLinkEmailed` or `PasswordLinkEmailFailed`, with the reason). An Admin who sends a link sees at once whether it went; if it didn't, the page shows the link to copy and give to the person. When a forgot-password email can't go, the Admins get an in-app notification (without the link), written to the outbox with the rest of the request and delivered by the engine.
- **Environments.** Wherever the notification engine has an email connection. Today that's nowhere until an Admin adds one.

## Security

- The token is 32 random bytes. Only its SHA-256 is stored (`shared.password_links`, db/083). It's in the link's `#fragment`, so it never reaches a server log.
- A link works once. A newer link for the same person, a password change made any other way, or the account being switched off or retired stops it working. Using it signs out every session (the user's session version).
- Forgot password answers the same, in the same time, whether or not the email has an account; the work happens after the answer. Unknown emails leave no trace.
- Limits: 5 forgot-password or access requests per address per 10 minutes, and 3 reset emails per account per hour.
- Links point at `SAMSYNC_SITE_URL` (Sync's own address), never at the request's Host header. Without it, no link is made in Azure.
- Every link made, sent, used or refused is in the audit log.
- The emails are plain text, say Sync, and have no images or tracked links.
