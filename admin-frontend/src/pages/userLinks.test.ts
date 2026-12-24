import { describe, expect, it } from 'vitest';
import { linkMessage } from './userLinks';

describe('linkMessage', () => {
  it('says the link was emailed', () => {
    expect(linkMessage('a@example.test', { sent: true, emailConnected: true, detail: 'Sent', purpose: 'reset' })).toBe(
      'Emailed a@example.test a link to reset their password (it works once, for 1 hour).'
    );
  });

  it('says plainly when email is not set up, and offers the link to pass on', () => {
    const text = linkMessage('a@example.test', {
      sent: false,
      emailConnected: false,
      detail: 'No email connection is switched on in the Admin console.',
      link: 'https://sync.example.test/set-password#token=abc',
      purpose: 'invite',
    });
    expect(text).toContain("Email isn't set up");
    expect(text).toContain('give it to a@example.test yourself');
    expect(text).toContain('3 days');
  });

  it('gives the server reason when the email server refused it', () => {
    const text = linkMessage('a@example.test', { sent: false, emailConnected: true, detail: 'mailbox full', link: 'x' });
    expect(text).toContain("The email couldn't be sent: mailbox full");
  });

  it('shows only the reason when no link could be made', () => {
    expect(linkMessage('a@example.test', { sent: false, emailConnected: false, detail: "Sync's web address isn't set." })).toBe(
      "Sync's web address isn't set."
    );
  });
});
