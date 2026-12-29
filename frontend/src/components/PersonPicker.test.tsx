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
const { chooseOption, chosenValue } = await import('./chooseOption');

async function show(props: { userId?: string; name?: string }) {
  const onChange = vi.fn();
  const container = document.createElement('div');
  const root = createRoot(container);
  const render = (p: { userId?: string; name?: string }) => act(async () => root.render(<PersonPicker kind="tasks" id="p" {...p} onChange={onChange} />));
  await render(props);
  const choose = (value: string) => act(async () => chooseOption(container, value));
  const options = () => [...container.querySelectorAll('[role="option"]')].map((o) => o.textContent);
  const shown = () => container.querySelector<HTMLInputElement>('input[role="combobox"]')!.value;
  return { container, onChange, choose, render, options, shown };
}

describe('PersonPicker (issue #486)', () => {
  it('picks a user by id and hands back their name', async () => {
    const { options, choose, onChange, render } = await show({});
    expect(options()).toEqual(['Not assigned', 'Ann Lee']);
    await choose('a');
    expect(onChange).toHaveBeenCalledWith('a', 'Ann Lee');
    await render({ userId: 'a', name: 'Ann Lee' });
    await choose('');
    expect(onChange).toHaveBeenLastCalledWith('', '');
  });

  it('shows an old typed name, and picking it again changes nothing', async () => {
    const { options, shown, choose, onChange } = await show({ name: 'Typed Name' });
    expect(options().slice(-1)[0]).toBe('Typed Name (not a Sync user)');
    expect(shown()).toBe('Typed Name (not a Sync user)');
    await choose('a');
    await choose('__old__');
    expect(onChange).toHaveBeenCalledTimes(1);
  });

  it('keeps someone who can no longer be assigned on the record', async () => {
    const { container, shown } = await show({ userId: 'c', name: 'Cat Fox' });
    expect(chosenValue(container)).toBe('c');
    expect(shown()).toBe("Cat Fox (can't be assigned)");
  });
});
