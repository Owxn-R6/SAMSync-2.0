import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant' }) }));
const fetchWithFallback = vi.fn(async () => ({ data: ['Jane Doe', 'John Smith', 'Sam Lee'] }));
vi.mock('../api/client', () => ({ fetchWithFallback }));

const { AccountManagerInput } = await import('./AccountManagerInput');
const { chooseOption, optionValues } = await import('./chooseOption');

function Harness({ initial }: { initial: string }) {
  const [value, setValue] = useState(initial);
  return <AccountManagerInput id="am" value={value} onChange={setValue} />;
}

describe('AccountManagerInput', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const suggested = () => optionValues(container);

  it('suggests the names in use, close matches included, and keeps typed text', async () => {
    await act(async () => root.render(<Harness initial="Jon Smth" />));
    expect(fetchWithFallback).toHaveBeenCalledWith('/accounts/account-managers', 'Consultant', []);
    expect(suggested()).toEqual(['John Smith']);
    act(() => chooseOption(container.querySelector('input')!, 'John Smith'));
    expect(container.querySelector('input')!.value).toBe('John Smith');

    const input = container.querySelector<HTMLInputElement>('input[role="combobox"]')!;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
      setter.call(input, 'A New Person');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(input.value).toBe('A New Person');
    expect(suggested()).toEqual([]);
  });
});

describe('AccountManagerInput for ITXM Specialist', () => {
  it('reads the names from the address it is given', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<AccountManagerInput value="" onChange={() => undefined} namesUrl="/accounts/itxm-specialists" />));
    expect(fetchWithFallback).toHaveBeenLastCalledWith('/accounts/itxm-specialists', 'Consultant', []);
    act(() => root.unmount());
  });
});
