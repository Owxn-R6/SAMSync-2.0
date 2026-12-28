import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { PageMotion } from './PageMotion';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let host: HTMLDivElement;
let root: Root;
const scrollTo = vi.fn();
const height = (y: number) => Object.defineProperty(window, 'scrollY', { value: y, configurable: true });

const show = (path: string, visit: string, back = false) =>
  act(() =>
    root.render(
      <PageMotion path={path} visit={visit} back={back}>
        <h1 key={path}>{path}</h1>
        <input key={`${path}-tick`} type="radio" name="tick" defaultChecked />
      </PageMotion>
    )
  );

beforeEach(() => {
  vi.stubGlobal('scrollTo', scrollTo);
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  show('/accounts', 'one', true);
  scrollTo.mockClear();
});

afterEach(() => {
  act(() => root.unmount());
  document.body.innerHTML = '';
  Reflect.deleteProperty(Element.prototype, 'animate');
  Reflect.deleteProperty(Element.prototype, 'getAnimations');
  height(0);
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

it('opens a new page at the top, and goes back to where the list was', () => {
  height(640);
  show('/accounts/a1', 'two');
  expect(scrollTo).toHaveBeenLastCalledWith(0, 0);

  height(90);
  show('/accounts', 'one', true);
  expect(scrollTo).toHaveBeenLastCalledWith(0, 640);

  // Forward again, to where the customer was
  show('/accounts/a1', 'two', true);
  expect(scrollTo).toHaveBeenLastCalledWith(0, 90);

  // The link at the top of the customer does the same as the back button
  show('/accounts', 'three');
  expect(scrollTo).toHaveBeenLastCalledWith(0, 90);
});

it('stays put when only the tab in the address changes', () => {
  show('/accounts', 'two');
  expect(scrollTo).not.toHaveBeenCalled();
});

// jsdom draws nothing, so sizes and animations are stood in for
function canMove(less: boolean) {
  const done = { finished: Promise.resolve(), pause: () => {}, play: () => {}, cancel: () => {} };
  const animate = vi.fn(() => done);
  Object.assign(Element.prototype, { animate, getAnimations: () => [] });
  vi.stubGlobal('matchMedia', () => ({ matches: less }));
  vi.spyOn(document, 'hidden', 'get').mockReturnValue(false);
  const box = { left: 0, top: 0, right: 900, bottom: 600, width: 900, height: 600, x: 0, y: 0 };
  vi.stubGlobal('DOMRect', function (left: number, top: number, width: number, height: number) {
    return { left, top, width, height, right: left + width, bottom: top + height };
  });
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockReturnValue(box as DOMRect);
  vi.useFakeTimers();
  return animate;
}

it('shows the old page folding into its row, where nobody can use it, then takes it away', () => {
  show('/accounts/a1', 'two');
  const animate = canMove(false);
  act(() =>
    root.render(
      <PageMotion path="/accounts" visit="one" back>
        <a href="/accounts/a1">Contoso</a>
        <input type="radio" name="tick" defaultChecked />
      </PageMotion>
    )
  );
  const old = document.querySelector<HTMLElement>('.page-ghost')!;
  expect(old.textContent).toBe('/accounts/a1');
  expect(old.inert).toBe(true);
  expect(old.getAttribute('aria-hidden')).toBe('true');
  // The old page's ticked option doesn't untick the one on the page
  expect(host.querySelector<HTMLInputElement>('input')!.checked).toBe(true);
  expect(animate).toHaveBeenCalled();
  act(() => void vi.advanceTimersByTime(1000));
  expect(document.querySelector('.page-ghost')).toBeNull();
});

it('moves nothing for anyone who asked for less movement', () => {
  const animate = canMove(true);
  show('/accounts/a1', 'two');
  expect(host.textContent).toBe('/accounts/a1');
  expect(document.querySelector('.page-ghost')).toBeNull();
  expect(animate).not.toHaveBeenCalled();
});
