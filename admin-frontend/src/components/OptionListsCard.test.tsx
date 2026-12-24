import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const lists = [
  {
    category: 'ActivityType',
    label: 'Customer activity type',
    values: [
      { id: 'a', name: 'Call', isActive: true },
      { id: 'b', name: 'Visit', isActive: false },
    ],
  },
];
const api = vi.hoisted(() => ({
  get: vi.fn(async () => lists),
  post: vi.fn(async () => ({})),
  put: vi.fn(async () => ({ records: 3 })),
}));
vi.mock('../api/adminApi', () => ({ adminApi: api }));

const { OptionListsCard } = await import('./OptionListsCard');

const setValue = (input: HTMLInputElement, value: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
};
const button = (root: Element, text: string) => [...root.querySelectorAll('button')].find((b) => b.textContent === text || b.getAttribute('aria-label') === text)!;

describe('OptionListsCard (issue #488)', () => {
  it('adds, renames, retires, brings back and moves values', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<OptionListsCard />));
    expect(container.textContent).toContain('Retired');
    expect(button(container, 'Move Call up').disabled).toBe(true);

    await act(async () => setValue(container.querySelector('[aria-label="New customer activity type"]')!, 'Lunch'));
    await act(async () => button(container, 'Add').click());
    expect(api.post).toHaveBeenCalledWith('/api/option-lists/ActivityType', { name: 'Lunch' });

    await act(async () => setValue(container.querySelector('[aria-label="Customer activity type: Call"]')!, 'Phone call'));
    await act(async () => button(container, 'Rename').click());
    expect(api.put).toHaveBeenCalledWith('/api/option-lists/ActivityType/a', { name: 'Phone call' });
    expect(container.querySelector('[role="status"]')!.textContent).toBe('Renamed "Call" to "Phone call" on 3 records.');

    await act(async () => button(container, 'Bring back').click());
    expect(api.put).toHaveBeenCalledWith('/api/option-lists/ActivityType/b', { isActive: true });
    await act(async () => button(container, 'Move Call down').click());
    expect(api.put).toHaveBeenCalledWith('/api/option-lists/ActivityType/order', { ids: ['b', 'a'] });
    act(() => root.unmount());
  });
});
