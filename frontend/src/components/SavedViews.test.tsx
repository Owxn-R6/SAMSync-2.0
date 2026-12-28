import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption, optionValues } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let userId = 'u1';
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ user: { id: userId } }) }));

const { SavedViews } = await import('./SavedViews');

const loadViews = (user: string, page: string): { name: string; state: unknown }[] => JSON.parse(window.localStorage.getItem(`samsync_saved_views:${user}:${page}`) ?? '[]');

type State = { search: string };

describe('SavedViews', () => {
  let container: HTMLDivElement;
  let root: Root;
  let current: State;
  const onApply = vi.fn();

  const render = () => act(() => root.render(<SavedViews<State> page="cases" current={current} onApply={onApply} />));
  const select = () => container.querySelector<HTMLInputElement>('input[aria-label="Saved views"]')!;
  const button = (label: string) => [...container.querySelectorAll('button')].find((b) => b.textContent === label)!;
  const choose = (value: string) =>
    act(() => chooseOption(select(), value));

  beforeEach(() => {
    window.localStorage.clear();
    userId = 'u1';
    current = { search: 'contoso' };
    onApply.mockReset();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.restoreAllMocks();
  });

  it('saves, reapplies, renames and deletes a view for the signed-in user only', async () => {
    render();
    vi.spyOn(window, 'prompt').mockReturnValueOnce('  My cases  ');
    act(() => button('Save view').click());
    expect(loadViews('u1', 'cases')).toEqual([{ name: 'My cases', state: { search: 'contoso' } }]);

    choose('');
    choose('My cases');
    expect(onApply).toHaveBeenCalledWith({ search: 'contoso' });

    vi.spyOn(window, 'prompt').mockReturnValueOnce('Renamed');
    act(() => button('Rename').click());
    expect(loadViews('u1', 'cases').map((v) => v.name)).toEqual(['Renamed']);

    userId = 'u2';
    render();
    expect(optionValues(select())).toHaveLength(1);
    userId = 'u1';
    render();

    act(() => button('Delete').click());
    await act(async () => [...document.querySelectorAll<HTMLButtonElement>('[role="alertdialog"] button')].find((b) => b.textContent === 'Delete')!.click());
    expect(loadViews('u1', 'cases')).toEqual([]);
  });

  it('ignores corrupt or malformed stored views', () => {
    window.localStorage.setItem('samsync_saved_views:u1:cases', '{not json');
    render();
    expect(optionValues(select())).toHaveLength(1);
    window.localStorage.setItem('samsync_saved_views:u1:cases', JSON.stringify([{ name: 'ok', state: {} }, { name: 1 }, null]));
    act(() => root.unmount());
    root = createRoot(container);
    render();
    expect(optionValues(select())).toEqual(['', 'ok']);
  });
});
