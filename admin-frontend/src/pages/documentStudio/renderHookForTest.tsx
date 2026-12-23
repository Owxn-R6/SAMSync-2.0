import { act } from 'react';
import { createRoot } from 'react-dom/client';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

/** Minimal renderHook for tests (the repo has no @testing-library). `result.current` is the latest render's value. */
export function renderHook<P, R>(hook: (props: P) => R, initialProps: P) {
  const result = { current: undefined as unknown as R };
  const Probe = ({ props }: { props: P }) => {
    result.current = hook(props);
    return null;
  };
  const root = createRoot(document.createElement('div'));
  act(() => root.render(<Probe props={initialProps} />));
  return {
    result,
    rerender: (props: P) => act(() => root.render(<Probe props={props} />)),
    unmount: () => act(() => root.unmount()),
  };
}
