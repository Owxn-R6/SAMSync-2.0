/** Issue #148: what happened to a set-your-password or reset link. `link` is only there when it couldn't be emailed. */
export interface LinkResult {
  sent: boolean;
  emailConnected: boolean;
  detail: string;
  link?: string | null;
  purpose?: string;
}

/** One plain sentence about a link's email, for the Users page banner. */
export function linkMessage(email: string, r: LinkResult): string {
  const kind =
    r.purpose === 'reset'
      ? 'reset their password (it works once, for 1 hour)'
      : 'choose their password (it works once, for 3 days)';
  if (r.sent) return `Emailed ${email} a link to ${kind}.`;
  if (!r.link) return r.detail;
  const why = r.emailConnected
    ? `The email couldn't be sent: ${r.detail}`
    : "Email isn't set up: no email connection is switched on in Connections.";
  return `${why} Copy the link below and give it to ${email} yourself. It lets them ${kind}.`;
}
