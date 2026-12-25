import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const state = { role: 'Admin' };
const apiJson = vi.fn();
vi.mock('../../auth/RoleContext', () => ({ useRole: () => ({ role: state.role }) }));
vi.mock('../../api/client', () => ({ apiJson }));

const { ContactPersonalData, AccountPersonalData } = await import('./PersonalData');

async function render(node: React.ReactNode) {
  const container = document.body.appendChild(document.createElement('div'));
  const root = createRoot(container);
  await act(async () => root.render(node));
  const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);
  return { container, button, done: () => { act(() => root.unmount()); container.remove(); } };
}

function type(el: HTMLInputElement, value: string) {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
}

// Issue #580
describe('PersonalData', () => {
  it('shows nothing to anyone but an Admin', async () => {
    state.role = 'Lead';
    const { container, done } = await render(<ContactPersonalData contactId="c1" />);
    expect(container.textContent).toBe('');
    done();
  });

  it('asks for a reason before anonymising a contact', async () => {
    state.role = 'Admin';
    apiJson.mockReset();
    apiJson.mockResolvedValue({ anonymised: true });
    const { container, button, done } = await render(<ContactPersonalData contactId="c1" />);
    await act(async () => button('Anonymise now')!.click());
    expect(container.textContent).toContain('cannot be undone');
    expect(button('Anonymise')!.disabled).toBe(true);
    await act(async () => type(container.querySelector('input')!, 'They asked'));
    await act(async () => button('Anonymise')!.click());
    expect(apiJson).toHaveBeenCalledWith('/personal-data/contacts/c1/anonymise', 'Admin', { method: 'POST', body: { reason: 'They asked' } });
    expect(container.textContent).toContain('Anonymised.');
    done();
  });

  it('hides account anonymise while on legal hold, and takes the hold off with a reason', async () => {
    state.role = 'Admin';
    apiJson.mockReset();
    apiJson.mockResolvedValueOnce({ legalHold: true }).mockResolvedValueOnce({ legalHold: false });
    const { container, button, done } = await render(<AccountPersonalData accountId="a1" />);
    expect(container.textContent).toContain('Under legal hold');
    expect(button('Anonymise all people data')).toBeUndefined();
    await act(async () => button('Take off legal hold')!.click());
    await act(async () => type(container.querySelector('input')!, 'Settled'));
    await act(async () => button('Take off hold')!.click());
    expect(apiJson).toHaveBeenLastCalledWith('/personal-data/accounts/a1/legal-hold', 'Admin', { method: 'PUT', body: { onHold: false, reason: 'Settled' } });
    expect(button('Anonymise all people data')).toBeDefined();
    done();
  });
});
