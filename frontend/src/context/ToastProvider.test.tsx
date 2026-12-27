import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { useToast } from './ToastContext';
import { ToastProvider } from './ToastProvider';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let host: HTMLDivElement;
let root: Root;
let less = false;
const Say = () => {
  const { showToast } = useToast();
  return <button onClick={() => showToast('Saved')}>Save</button>;
};

beforeEach(() => {
  vi.useFakeTimers();
  vi.stubGlobal('matchMedia', () => ({ matches: less }));
  vi.spyOn(document, 'hidden', 'get').mockReturnValue(false);
  Object.assign(Element.prototype, { animate: () => {} });
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  act(() => root.render(<ToastProvider><Say /></ToastProvider>));
  act(() => host.querySelector('button')!.click());
});

afterEach(() => {
  act(() => root.unmount());
  host.remove();
  Reflect.deleteProperty(Element.prototype, 'animate');
  vi.useRealTimers();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const dismiss = () => act(() => host.querySelector<HTMLElement>('[aria-label="Dismiss notification"]')!.click());

it('fades a message away, then removes it', () => {
  dismiss();
  expect(host.querySelector('.toast')!.className).toContain('toast-leaving');
  act(() => void vi.advanceTimersByTime(300));
  expect(host.querySelector('.toast')).toBeNull();
});

it('removes it at once for less movement', () => {
  less = true;
  dismiss();
  expect(host.querySelector('.toast')).toBeNull();
  less = false;
});
