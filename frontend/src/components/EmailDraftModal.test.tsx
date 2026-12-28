import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const templates = [
  {
    id: 'tpl-1',
    name: 'Vulnerability notification',
    category: 'Vulnerability',
    subject: '[Action] {{platform}} update for {{customerName}} ({{date}})',
    body: 'Hi {{contactName}},\nPlease update {{platform}} on {{date}}.',
  },
  {
    id: 'tpl-2',
    name: 'Incident update',
    category: 'Incident',
    subject: '[Incident] {{platform}} for {{customerName}}',
    body: 'Hi {{contactName}}, investigating incident on {{date}}.',
  },
];

let statusResponse = { canSend: true, smtpConfigured: true, isDemo: false, reason: null as string | null };
const recipientsResponse = {
  contacts: [
    {
      contactId: 'c-lead',
      fullName: 'Alice Lead',
      email: 'alice@contoso.test',
      hasValidEmail: true,
      isSuppressed: false,
      isLeadContact: true,
      applicationRole: 'SAM Lead',
    },
    {
      contactId: 'c-cc',
      fullName: 'Bob Member',
      email: 'bob@contoso.test',
      hasValidEmail: true,
      isSuppressed: false,
      isLeadContact: false,
      applicationRole: 'User',
    },
    {
      contactId: 'c-out',
      fullName: 'Cara OptedOut',
      email: 'cara@contoso.test',
      hasValidEmail: true,
      isSuppressed: true,
      isLeadContact: false,
      applicationRole: 'User',
    },
    {
      contactId: 'c-bad',
      fullName: 'Dan NoEmail',
      email: '',
      hasValidEmail: false,
      isSuppressed: false,
      isLeadContact: false,
      applicationRole: 'User',
    },
  ],
  staffUsers: [{ id: 'u-staff', fullName: 'Jordan Staff', email: 'jordan@softcat.test' }],
};
let sendResponse = {
  sentAccountCount: 1,
  sentRecipientCount: 3,
  activityIds: ['act-1'],
  skipped: [],
  failed: [],
};

const apiJson = vi.fn(async (path: string) => {
  if (path === '/email-templates') return templates;
  if (path === '/customer-emails/status') return statusResponse;
  if (path.startsWith('/customer-emails/recipients')) return recipientsResponse;
  if (path === '/customer-emails/send') return sendResponse;
  throw new Error(`Unexpected path: ${path}`);
});
const showToast = vi.fn();
const writeText = vi.fn().mockResolvedValue(undefined);

vi.mock('../api/client', () => ({ apiJson }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));

const { EmailDraftModal } = await import('./EmailDraftModal');

const setInput = (el: HTMLInputElement | HTMLTextAreaElement, value: string) => {
  const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const setSelect = (el: HTMLSelectElement, value: string) => {
  Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('change', { bubbles: true }));
};
const btn = (root: Element, text: string) =>
  [...root.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)!;

describe('EmailDraftModal', () => {
  beforeEach(() => {
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    statusResponse = { canSend: true, smtpConfigured: true, isDemo: false, reason: null };
    sendResponse = { sentAccountCount: 1, sentRecipientCount: 3, activityIds: ['act-1'], skipped: [], failed: [] };
    apiJson.mockClear();
    showToast.mockClear();
    writeText.mockClear();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('auto-fills known fields, flags unfilled placeholders, keeps edits local, and copies draft parts', async () => {
    const onClose = vi.fn();
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);

    await act(async () =>
      root.render(
        <EmailDraftModal
          context={{ customerName: 'Contoso', platform: 'Snow Atlas' }}
          onClose={onClose}
        />
      )
    );

    expect(apiJson).toHaveBeenCalledWith('/email-templates', 'Consultant');
    expect(apiJson).toHaveBeenCalledWith('/customer-emails/status', 'Consultant');

    const subjectInput = container.querySelector('#draft-subject') as HTMLInputElement;
    const bodyInput = container.querySelector('#draft-body') as HTMLTextAreaElement;
    expect(subjectInput.value).toBe('[Action] Snow Atlas update for Contoso ({{date}})');
    expect(bodyInput.value).toBe('Hi {{contactName}},\nPlease update Snow Atlas on {{date}}.');
    expect(container.textContent).toContain('Unfilled placeholders: {{date}}, {{contactName}}');

    await act(async () => {
      setInput(subjectInput, 'Custom subject');
      setInput(bodyInput, 'Custom body');
    });
    expect(subjectInput.value).toBe('Custom subject');

    await act(async () => btn(container, 'Copy subject').click());
    expect(writeText).toHaveBeenCalledWith('Custom subject');
    await act(async () => btn(container, 'Copy body').click());
    expect(writeText).toHaveBeenCalledWith('Custom body');
    await act(async () => btn(container, 'Copy all').click());
    expect(writeText).toHaveBeenCalledWith('Subject: Custom subject\n\nCustom body');
    expect(showToast).toHaveBeenCalledTimes(3);

    await act(async () => setSelect(container.querySelector('#draft-category')!, 'Incident'));
    expect(subjectInput.value).toBe('[Incident] Snow Atlas for Contoso');
    await act(async () => setSelect(container.querySelector('#draft-category')!, ''));
    await act(async () => setSelect(container.querySelector('#draft-template')!, 'tpl-1'));
    expect(subjectInput.value).toBe('[Action] Snow Atlas update for Contoso ({{date}})');

    act(() => root.unmount());
    container.remove();
  });

  it('loads account recipients, disables opted-out and invalid emails, and sends direct email with onSent', async () => {
    const onClose = vi.fn();
    const onSent = vi.fn();
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);

    await act(async () =>
      root.render(
        <EmailDraftModal
          accountId="acc-1"
          context={{ customerName: 'Contoso', platform: 'Snow Atlas', date: '2026-12-26' }}
          onSent={onSent}
          onClose={onClose}
        />
      )
    );

    expect(apiJson).toHaveBeenCalledWith('/customer-emails/recipients?accountId=acc-1', 'Consultant');

    const toLead = container.querySelector('input[aria-label="To Alice Lead"]') as HTMLInputElement;
    const ccBob = container.querySelector('input[aria-label="Cc Bob Member"]') as HTMLInputElement;
    const toOut = container.querySelector('input[aria-label="To Cara OptedOut"]') as HTMLInputElement;
    const toBad = container.querySelector('input[aria-label="To Dan NoEmail"]') as HTMLInputElement;

    expect(toLead.checked).toBe(true);
    expect(toOut.disabled).toBe(true);
    expect(toBad.disabled).toBe(true);
    expect(container.textContent).toContain('Opted out');
    expect(container.textContent).toContain('No email');
    expect(container.textContent).toContain('Lead');

    await act(async () => {
      ccBob.click();
    });
    expect(ccBob.checked).toBe(true);

    // Enable CC Sync colleague and add ad-hoc email
    const staffCheckbox = [...container.querySelectorAll('label')]
      .find((l) => l.textContent?.includes('CC Sync colleague'))!
      .querySelector('input[type="checkbox"]') as HTMLInputElement;
    await act(async () => {
      staffCheckbox.click();
    });
    await act(async () => {
      setInput(container.querySelector('#draft-additional-email') as HTMLInputElement, 'extra@contoso.test');
    });

    // Test Select all / Lead only toggling
    await act(async () => btn(container, 'Select all').click());
    expect((container.querySelector('input[aria-label="To Bob Member"]') as HTMLInputElement).checked).toBe(true);
    await act(async () => btn(container, 'Lead only').click());
    expect((container.querySelector('input[aria-label="To Bob Member"]') as HTMLInputElement).checked).toBe(false);
    await act(async () => {
      (container.querySelector('input[aria-label="Cc Bob Member"]') as HTMLInputElement).click();
    });

    await act(async () => btn(container, 'Send & log to customer(s)').click());

    expect(apiJson).toHaveBeenCalledWith('/customer-emails/send', 'Consultant', {
      method: 'POST',
      body: {
        accountId: 'acc-1',
        toContactIds: ['c-lead'],
        ccContactIds: ['c-cc'],
        ccUserIds: ['u-staff'],
        additionalToEmails: ['extra@contoso.test'],
        subject: '[Action] Snow Atlas update for Contoso (2026-12-26)',
        body: 'Hi {{contactName}},\nPlease update Snow Atlas on 2026-12-26.',
        templateId: 'tpl-1',
        replyToSender: true,
        includeUnsubscribeLink: false,
      },
    });
    expect(onSent).toHaveBeenCalledTimes(1);
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(showToast).toHaveBeenCalledWith('Sent email to 3 recipients across 1 customer.');

    act(() => root.unmount());
    container.remove();
  });

  it('supports mailing list recipient ticking and locks unsubscribe link for multi-account sends', async () => {
    const onClose = vi.fn();
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);

    const mailingRecipients = [
      { contactId: 'm-1', name: 'Alice Acme', email: 'alice@acme.test', accountName: 'Acme' },
      { contactId: 'm-2', name: 'Bob Beta', email: 'bob@beta.test', accountName: 'Beta' },
    ];

    await act(async () =>
      root.render(
        <EmailDraftModal
          mailingRecipients={mailingRecipients}
          context={{ date: '2026-12-26' }}
          onClose={onClose}
        />
      )
    );

    expect(container.textContent).toContain('2 contacts across 2 customers selected');

    const unsubCheckbox = [...container.querySelectorAll('label')]
      .find((l) => l.textContent?.includes('Include unsubscribe link'))!
      .querySelector('input[type="checkbox"]') as HTMLInputElement;
    expect(unsubCheckbox.checked).toBe(true);
    expect(unsubCheckbox.disabled).toBe(true);

    // Untick Bob Beta
    await act(async () => {
      (container.querySelector('input[aria-label="Select Bob Beta"]') as HTMLInputElement).click();
    });
    expect(container.textContent).toContain('1 contact across 1 customer selected');
    expect(unsubCheckbox.disabled).toBe(false);

    // Filter and re-tick
    await act(async () => {
      setInput(container.querySelector('#draft-mailing-filter') as HTMLInputElement, 'Beta');
    });
    expect(container.querySelector('input[aria-label="Select Alice Acme"]')).toBeNull();
    await act(async () => {
      (container.querySelector('input[aria-label="Select Bob Beta"]') as HTMLInputElement).click();
    });
    expect(container.textContent).toContain('2 contacts across 2 customers selected');

    await act(async () => btn(container, 'Send & log to customer(s)').click());
    expect(apiJson).toHaveBeenLastCalledWith('/customer-emails/send', 'Consultant', {
      method: 'POST',
      body: expect.objectContaining({
        accountId: null,
        toContactIds: ['m-1', 'm-2'],
        includeUnsubscribeLink: true,
      }),
    });

    act(() => root.unmount());
    container.remove();
  });

  it('disables Send & log to customer(s) with inline explanation when SMTP is off', async () => {
    statusResponse = {
      canSend: false,
      smtpConfigured: false,
      isDemo: false,
      reason: 'No SMTP email connection is switched on in the Admin console.',
    };

    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);

    await act(async () =>
      root.render(<EmailDraftModal accountId="acc-1" onClose={vi.fn()} />)
    );

    const sendBtn = btn(container, 'Send & log to customer(s)') as HTMLButtonElement;
    expect(sendBtn.disabled).toBe(true);
    expect(container.textContent).toContain('No SMTP email connection is switched on in the Admin console.');

    act(() => root.unmount());
    container.remove();
  });

  it('supports simulated sending in demo mode without SMTP', async () => {
    statusResponse = {
      canSend: true,
      smtpConfigured: false,
      isDemo: true,
      reason: null,
    };
    sendResponse = {
      sentAccountCount: 1,
      sentRecipientCount: 1,
      activityIds: ['act-demo-1'],
      skipped: [],
      failed: [],
      simulated: true,
    } as typeof sendResponse;

    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);

    await act(async () =>
      root.render(
        <EmailDraftModal
          accountId="acc-1"
          context={{ customerName: 'Demo Co', platform: 'SLM', contactName: 'Alice Lead' }}
          onClose={vi.fn()}
        />
      )
    );

    expect(container.textContent).toContain('Demo mode: emails are simulated (nothing is emailed).');
    const simBtn = btn(container, 'Simulate send & log to customer(s)') as HTMLButtonElement;
    expect(simBtn.disabled).toBe(false);

    await act(async () => simBtn.click());
    expect(showToast).toHaveBeenLastCalledWith(
      'Simulated email to 1 recipient across 1 customer (demo mode — no real email sent).'
    );

    act(() => root.unmount());
    container.remove();
  });
});
