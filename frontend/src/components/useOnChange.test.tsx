import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { expect, it, vi } from 'vitest';
import { useOnChange } from './useOnChange';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

it('runs once per change of key, not on mount, and handles function keys', () => {
  const onChange = vi.fn();
  const Probe = ({ k }: { k: unknown }) => {
    useOnChange(k, onChange);
    return null;
  };
  const root = createRoot(document.createElement('div'));
  const render = (k: unknown) => act(() => root.render(<Probe k={k} />));
  const fn = () => {
    throw new Error('a function key must not be called');
  };
  render('a');
  render('a');
  expect(onChange).toHaveBeenCalledTimes(0);
  render('b');
  render(fn);
  render(fn);
  expect(onChange).toHaveBeenCalledTimes(2);
  act(() => root.unmount());
});
