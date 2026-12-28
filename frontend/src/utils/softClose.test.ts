// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { installDialogFocus } from './dialogFocus';
import { LEAVE_MS } from './motion';
import { installSoftClose } from './softClose';

let uninstall: (() => void)[];
let less: boolean;
beforeEach(() => {
  less = false;
  vi.stubGlobal('matchMedia', () => ({ matches: less }));
  vi.spyOn(document, 'hidden', 'get').mockReturnValue(false);
  Object.assign(Element.prototype, { animate: () => {} });
  uninstall = [installDialogFocus(), installSoftClose()];
  document.body.innerHTML = '<button id="opener">Open</button><main></main>';
});
afterEach(() => {
  uninstall.forEach((off) => off());
  document.body.innerHTML = '';
  Reflect.deleteProperty(Element.prototype, 'animate');
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const wait = (ms = 0) => new Promise((r) => setTimeout(r, ms));
const main = () => document.querySelector('main')!;
async function open(name: string) {
  const el = document.createElement('div');
  el.className = 'overlay';
  el.innerHTML = `<div class="drawer"><div class="drawer-body"><input value="${name}"></div></div>`;
  main().append(el);
  await wait();
  return el;
}

it('fades a closed panel away where nobody can use it, and gives focus back straight away', async () => {
  document.getElementById('opener')!.focus();
  const panel = await open('a');
  panel.remove();
  await wait();
  const going = panel.closest<HTMLElement>('.leaving')!;
  expect(going.inert).toBe(true);
  expect(going.getAttribute('aria-hidden')).toBe('true');
  expect(document.activeElement).toBe(document.getElementById('opener'));
  await wait(LEAVE_MS + 40);
  expect(document.querySelector('.leaving, .drawer')).toBeNull();
});

it('goes at once for less movement, and when another box takes its place', async () => {
  less = true;
  (await open('a')).remove();
  await wait();
  expect(document.querySelector('.leaving')).toBeNull();

  less = false;
  const first = await open('b');
  const second = first.cloneNode(true);
  first.replaceWith(second);
  await wait();
  expect(document.querySelector('.leaving')).toBeNull();
  expect(second.isConnected).toBe(true);
});
