import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it } from 'vitest';
import { forgetListState, useListState } from './useListState';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

type State = [string, (v: string) => void];
const Probe = ({ storeKey, onState }: { storeKey: string | null; onState: (s: State) => void }) => {
  onState(useListState(storeKey, ''));
  return null;
};
// Mounts the list, optionally types into it, and unmounts it, as opening a record does
const visit = (storeKey: string | null, typed?: string) => {
  let state: State = ['', () => undefined];
  const root = createRoot(document.createElement('div'));
  act(() => root.render(<Probe storeKey={storeKey} onState={(s) => (state = s)} />));
  const shown = state[0];
  if (typed !== undefined) act(() => state[1](typed));
  act(() => root.unmount());
  return shown;
};

describe('useListState', () => {
  it('gives a list its last value back when it opens again, until forgotten', () => {
    visit('test.search', 'acme');
    expect(visit('test.search')).toBe('acme');
    forgetListState();
    expect(visit('test.search')).toBe('');
  });

  it('remembers nothing without a key', () => {
    visit(null, 'acme');
    expect(visit(null)).toBe('');
  });
});
