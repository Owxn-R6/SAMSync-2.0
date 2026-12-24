import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { AccountManagersCard } from './AccountManagersCard';
import { chooseOption } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn() },
}));

const change = (el: HTMLInputElement | HTMLSelectElement, value: string) => {
  const proto = el instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event(el instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true }));
};

describe('AccountManagersCard', () => {
  let container: HTMLDivElement;
  let root: Root;
  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    vi.mocked(adminApi.get).mockResolvedValue({ available: true, managers: [{ name: 'Jon Smith', customers: 1 }, { name: 'John Smith', customers: 3 }] });
    vi.mocked(adminApi.post).mockResolvedValue({ customers: 1 });
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('merges one spelling into another and says how many customers changed', async () => {
    await act(async () => root.render(<AccountManagersCard />));
    expect(container.textContent).toContain('2 names in use');
    const button = [...container.querySelectorAll('button')].find((b) => b.textContent === 'Merge')!;
    expect(button.disabled).toBe(true);

    await act(async () => {
      chooseOption(container, 'Jon Smith');
      change(container.querySelector('input[placeholder="Name to keep"]')!, 'John Smith');
    });
    expect(button.disabled).toBe(false);
    await act(async () => button.click());

    expect(adminApi.post).toHaveBeenCalledWith('/api/account-managers/merge', { from: 'Jon Smith', to: 'John Smith' });
    expect(container.querySelector('[role="status"]')!.textContent).toBe('Merged "Jon Smith" into "John Smith": 1 customer changed.');
  });
});
