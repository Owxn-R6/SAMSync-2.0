// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it } from 'vitest';
import { installDialogFocus } from './dialogFocus';

let uninstall: () => void;
beforeEach(() => {
  uninstall = installDialogFocus();
});
afterEach(() => {
  uninstall();
  document.body.innerHTML = '';
});

const tick = () => new Promise((r) => setTimeout(r));
const press = (key: string, shiftKey = false) =>
  document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key, shiftKey, bubbles: true, cancelable: true }));
const $ = (id: string) => document.getElementById(id)!;

it('moves focus in, traps Tab, closes on Escape and returns focus', async () => {
  document.body.innerHTML = '<button id="opener">Open</button>';
  $('opener').focus();
  const wrap = document.createElement('div');
  wrap.innerHTML = `<div class="drawer"><div class="drawer-header"><h3>Edit</h3><button id="x" aria-label="Close">x</button></div>
    <div class="drawer-body"><input id="first"></div><button id="last">Save</button></div>`;
  $('opener').after(wrap);
  wrap.querySelector('#x')!.addEventListener('click', () => wrap.remove());
  await tick();

  expect(document.activeElement).toBe($('first'));
  expect(wrap.firstElementChild!.getAttribute('role')).toBe('dialog');
  $('last').focus();
  press('Tab');
  expect(document.activeElement).toBe($('x'));
  press('Tab', true);
  expect(document.activeElement).toBe($('last'));

  press('Escape');
  await tick();
  expect(wrap.isConnected).toBe(false);
  expect(document.activeElement).toBe($('opener'));
});
