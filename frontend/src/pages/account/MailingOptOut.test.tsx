import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const state = { role: 'CJT' };
const apiJson = vi.fn();
vi.mock('../../auth/RoleContext', () => ({ useRole: () => ({ role: state.role }) }));
vi.mock('../../api/client', () => ({ apiJson }));

const { MailingOptOut } = await import('./MailingOptOut');

async function render(canWrite = true) {
  const container = document.body.appendChild(document.createElement('div'));
  const root = createRoot(container);
  await act(async () => root.render(<MailingOptOut contactId="c1" canWrite={canWrite} />));
  const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === text);
  return { container, button, done: () => { act(() => root.unmount()); container.remove(); } };
}

function choose(el: HTMLSelectElement | HTMLInputElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')!.set!;
  setter.call(el, value);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
}

// Issue #138
describe('MailingOptOut', () => {
  it('lets CJT record an opt-out with a required source, then shows who did it; CJT cannot remove it', async () => {
    state.role = 'CJT';
    apiJson.mockReset();
    apiJson.mockResolvedValueOnce({ optedOut: false, hasEmail: true });
    apiJson.mockResolvedValueOnce({ optedOut: true, hasEmail: true, source: 'Staff', channel: 'Phone', note: 'Called in', createdAt: '2026-12-24T10:00:00Z', by: 'Casey Cjt' });
    const { container, button, done } = await render();

    await act(async () => button('Opt out of mailings')!.click());
    expect(button('Record opt-out')!.disabled).toBe(true);
    await act(async () => choose(container.querySelector<HTMLSelectElement>('#optout-channel')!, 'Phone'));
    await act(async () => choose(container.querySelector<HTMLInputElement>('#optout-note')!, 'Called in'));
    await act(async () => button('Record opt-out')!.click());

    expect(apiJson).toHaveBeenLastCalledWith('/mailing-list/opt-out/c1', 'CJT', { method: 'POST', body: { channel: 'Phone', note: 'Called in' } });
    expect(container.textContent).toContain('Opted out of mailings (24 Dec 2026, by Casey Cjt');
    expect(button('Remove opt-out')).toBeUndefined();
    done();
  });

  it('shows a link opt-out as such, and an Admin can remove a staff one only with a reason', async () => {
    state.role = 'Admin';
    apiJson.mockReset();
    apiJson.mockResolvedValueOnce({ optedOut: true, hasEmail: true, source: 'Unsubscribe link', createdAt: '2026-12-20T10:00:00Z', by: null });
    let view = await render();
    expect(view.container.textContent).toContain('via unsubscribe link');
    expect(view.button('Remove opt-out')).toBeUndefined();
    view.done();

    apiJson.mockResolvedValueOnce({ optedOut: true, hasEmail: true, source: 'Staff', channel: 'Email', createdAt: '2026-12-20T10:00:00Z', by: 'Casey Cjt' });
    apiJson.mockResolvedValueOnce({ optedOut: false, hasEmail: true });
    view = await render();
    await act(async () => view.button('Remove opt-out')!.click());
    expect(view.button('Remove opt-out')!.disabled).toBe(true);
    await act(async () => choose(view.container.querySelector<HTMLInputElement>('#optout-reason')!, 'Wrong contact'));
    await act(async () => view.button('Remove opt-out')!.click());
    expect(apiJson).toHaveBeenLastCalledWith('/mailing-list/opt-out/c1/remove', 'Admin', { method: 'POST', body: { reason: 'Wrong contact' } });
    expect(view.container.textContent).toContain('On mailing lists.');
    view.done();
  });
});
