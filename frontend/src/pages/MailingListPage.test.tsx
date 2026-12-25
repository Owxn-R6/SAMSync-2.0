import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const apiJson = vi.fn(async (path: string) =>
  path.endsWith('/preview')
    ? {
        recipients: [{ contactId: 'c1', name: 'Alex Example', email: 'alex@example.test', accountName: 'Contoso' }],
        excluded: [{ contactId: 'c2', name: 'Sam Sample', accountName: 'Contoso', reason: 'Unsubscribed' }],
        maxRecipients: 1000,
      }
    : { count: 1, bcc: 'alex@example.test', unsubscribeUrl: 'https://sync.example.test/unsubscribe#t=l.x.y' }
);
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', can: () => true }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: vi.fn() }) }));
vi.mock('../api/client', () => ({ apiJson }));

const { MailingListPage } = await import('./MailingListPage');

// Issue #138
describe('MailingListPage', () => {
  it('previews who is in and who is left out and why, then gives a BCC list and the unsubscribe link', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter>
          <MailingListPage />
        </MemoryRouter>
      )
    );
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(container.textContent).toContain('1 person to email');
    expect(container.textContent).toContain('Unsubscribed');
    // A left-out contact's address is never shown
    expect(container.textContent).not.toContain('sam@');

    await act(async () => [...container.querySelectorAll('button')].find((b) => b.textContent === 'Get the BCC list')!.click());
    expect(apiJson).toHaveBeenLastCalledWith('/mailing-list/export', 'Admin', { method: 'POST', body: { search: '', leadOnly: false } });
    expect(container.querySelector<HTMLTextAreaElement>('#mailing-bcc')!.value).toBe('alex@example.test');
    expect(container.querySelector<HTMLInputElement>('#mailing-unsubscribe')!.value).toContain('/unsubscribe#t=');
    expect(container.textContent).toContain('BCC');
    act(() => root.unmount());
    container.remove();
  });
});
