import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { ErrorBoundary } from './ErrorBoundary';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const Probe = ({ dirty }: { dirty: boolean }) => {
  useUnsavedWarning(dirty);
  return null;
};
const Broken = (): never => {
  throw new Error('boom');
};
/** True when the page asked the browser to confirm leaving. */
const asksBeforeLeaving = () => !window.dispatchEvent(new Event('beforeunload', { cancelable: true }));

afterEach(() => vi.restoreAllMocks());

describe('useUnsavedWarning', () => {
  it('asks only while there are unsaved edits', () => {
    const root = createRoot(document.createElement('div'));
    act(() => root.render(<Probe dirty={false} />));
    expect(asksBeforeLeaving()).toBe(false);
    act(() => root.render(<Probe dirty />));
    expect(asksBeforeLeaving()).toBe(true);
    act(() => root.render(<Probe dirty={false} />));
    expect(asksBeforeLeaving()).toBe(false);
    act(() => root.unmount());
  });
});

describe('ErrorBoundary', () => {
  it('shows a reload button instead of a blank page', () => {
    vi.spyOn(console, 'error').mockImplementation(() => {});
    const container = document.createElement('div');
    const root = createRoot(container);
    act(() =>
      root.render(
        <ErrorBoundary>
          <Broken />
        </ErrorBoundary>,
      ),
    );
    expect(container.querySelector('[role="alert"] button')?.textContent).toBe('Reload');
    act(() => root.unmount());
  });
});
