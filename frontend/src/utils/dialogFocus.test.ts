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

it('asks before discarding edits on Escape, X and backdrop, and not otherwise', async () => {
  const asked = () => document.querySelector('[role="alertdialog"]');
  const answer = async (yes: boolean) => {
    await tick();
    asked()!.querySelectorAll('button')[yes ? 1 : 0].click();
    await tick();
  };
  document.body.innerHTML = `<div class="overlay" data-dismiss><div class="modal"><div class="modal-header">
    <button id="x" aria-label="Close">x</button></div><div class="modal-body"><input id="name" value="a">
    <input id="find" type="search"></div></div></div>`;
  let closed = 0;
  let own = 0;
  const overlay = document.body.firstElementChild as HTMLElement;
  // Stand-ins for React's handlers and a dialog's own Escape listener
  overlay.addEventListener('click', () => closed++);
  const ownEscape = () => own++;
  window.addEventListener('keydown', ownEscape);
  await tick();
  const type = (id: string, value: string) => {
    ($(id) as HTMLInputElement).value = value;
    $(id).dispatchEvent(new Event('input', { bubbles: true }));
  };

  type('find', 'zz');
  $('x').click();
  expect([closed, asked()]).toEqual([1, null]);

  type('name', 'b');
  for (const close of [() => press('Escape'), () => $('x').click(), () => overlay.click()]) {
    close();
    expect(asked()!.textContent).toContain('Discard changes?');
    await answer(false);
    expect([closed, asked()]).toEqual([1, null]);
  }
  expect(own).toBe(0);

  press('Escape');
  await answer(true);
  expect([closed, asked()]).toEqual([2, null]);

  type('name', 'a');
  press('Escape');
  expect([closed, asked()]).toEqual([3, null]);
  window.removeEventListener('keydown', ownEscape);
});

it('leaves Escape to an open list inside the dialog', async () => {
  document.body.innerHTML = `<div class="drawer"><div class="drawer-header"><button id="x" aria-label="Close">x</button></div>
    <div class="drawer-body"><input id="pick" role="combobox" aria-expanded="true"></div></div>`;
  let closed = 0;
  $('x').addEventListener('click', () => closed++);
  await tick();
  $('pick').focus();
  press('Escape');
  expect(closed).toBe(0);
  $('pick').setAttribute('aria-expanded', 'false');
  press('Escape');
  expect(closed).toBe(1);
});
