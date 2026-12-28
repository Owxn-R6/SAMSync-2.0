import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const dataSets = [
  { key: 'contacts_inactive', label: 'Contacts no longer at the customer', action: 'Anonymise', defaultDays: 730, enabled: false, days: 730 },
  { key: 'password_links', label: 'Expired password and invite links', action: 'Deleted.', defaultDays: 30, enabled: false, days: 30 },
];
const api = vi.hoisted(() => ({
  get: vi.fn(),
  put: vi.fn(),
  post: vi.fn(),
}));
vi.mock('../api/adminApi', () => ({ adminApi: api }));

const { RetentionCard } = await import('./RetentionCard');

const button = (root: Element, text: string) => [...root.querySelectorAll('button')].find((b) => b.textContent === text)!;

const type = (input: HTMLInputElement, value: string) =>
  act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });

// Issue #580
describe('RetentionCard', () => {
  it('starts all off, previews without saving, and asks before switching one on', async () => {
    api.get.mockResolvedValue({ available: true, minDays: 30, maxDays: 3650, dataSets });
    api.post.mockResolvedValue({ live: { contacts_inactive: 3, password_links: 0 }, demo: null });
    api.put.mockImplementation(async (_: string, body: { rules: Record<string, { enabled: boolean; days: number }> }) => ({
      available: true, minDays: 30, maxDays: 3650,
      dataSets: dataSets.map((d) => ({ ...d, ...body.rules[d.key] })),
    }));
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<RetentionCard />));

    expect(container.textContent).toContain('0 of 2 on');
    await act(async () => button(container, 'Preview').click());
    expect(api.post).toHaveBeenCalledWith('/api/retention/preview');
    expect(container.textContent).toContain('Would change now');
    expect(api.put).not.toHaveBeenCalled();

    await act(async () => container.querySelector<HTMLInputElement>('[aria-label="Contacts no longer at the customer on"]')!.click());
    // Nothing is saved until DELETE is typed
    await act(async () => button(container, 'Save').click());
    const dialog = document.querySelector<HTMLElement>('[role=dialog]')!;
    expect(dialog.textContent).toContain('cannot be undone');
    expect(button(dialog, 'Switch on').disabled).toBe(true);
    expect(api.put).not.toHaveBeenCalled();
    await type(dialog.querySelector('input')!, 'DELETE');
    await act(async () => button(dialog, 'Switch on').click());
    expect(document.querySelector('[role=dialog]')).toBeNull();
    expect(api.put).toHaveBeenCalledWith('/api/retention', {
      rules: { contacts_inactive: { enabled: true, days: 730 }, password_links: { enabled: false, days: 30 } },
    });
    expect(container.textContent).toContain('1 of 2 on');
    act(() => root.unmount());
    container.remove();
  });
});
