import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const users = [
  { id: 'a', fullName: 'Ann Lee', isActive: true },
  { id: 'c', fullName: 'Cat Fox', isActive: true, canBeAssigned: false },
];
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ users }) }));
const { PersonPicker } = await import('./PersonPicker');

async function show(props: { userId?: string; name?: string }) {
  const onChange = vi.fn();
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<PersonPicker id="p" {...props} onChange={onChange} />));
  const select = container.querySelector('select')!;
  const choose = (value: string) =>
    act(async () => {
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, value);
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
  return { select, onChange, choose, options: [...select.options].map((o) => o.text) };
}

describe('PersonPicker (issue #486)', () => {
  it('picks a user by id and hands back their name', async () => {
    const { options, choose, onChange } = await show({});
    expect(options).toEqual(['Not assigned', 'Ann Lee']);
    await choose('a');
    expect(onChange).toHaveBeenCalledWith('a', 'Ann Lee');
    await choose('');
    expect(onChange).toHaveBeenLastCalledWith('', '');
  });

  it('shows an old typed name, and picking it again changes nothing', async () => {
    const { select, options, choose, onChange } = await show({ name: 'Typed Name' });
    expect(options.slice(-1)[0]).toBe('Typed Name (not a Sync user)');
    expect(select.selectedOptions[0].text).toBe('Typed Name (not a Sync user)');
    await choose('a');
    await choose('__old__');
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it('keeps someone who can no longer be assigned on the record', async () => {
    const { select } = await show({ userId: 'c', name: 'Cat Fox' });
    expect(select.value).toBe('c');
    expect(select.selectedOptions[0].text).toBe("Cat Fox (can't be assigned)");
  });
});
