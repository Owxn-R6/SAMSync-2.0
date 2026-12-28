// @vitest-environment jsdom
import { afterEach, beforeEach, expect, it } from 'vitest';
import { installDialogFocus } from '../utils/dialogFocus';
import { confirmDialog } from './confirmDialog';

let uninstall: () => void;
beforeEach(() => {
  uninstall = installDialogFocus();
});
afterEach(() => {
  uninstall();
  document.body.innerHTML = '';
});

const tick = () => new Promise((r) => setTimeout(r));
const button = (text: string) => [...document.querySelectorAll('button')].find((b) => b.textContent === text)!;
const ask = async () => {
  const answer = confirmDialog({ title: 'Delete case?', message: "You can't undo this.", confirmLabel: 'Delete', danger: true });
  await tick();
  return { answer };
};

it('confirms, cancels and closes on Escape, returning focus to the trigger each time', async () => {
  const trigger = document.body.appendChild(document.createElement('button'));
  trigger.focus();

  let { answer } = await ask();
  const box = document.querySelector('[role="alertdialog"]')!;
  expect(document.getElementById(box.getAttribute('aria-labelledby')!)!.textContent).toBe('Delete case?');
  expect(document.activeElement).toBe(button('Cancel'));
  expect(button('Delete').className).toContain('btn-danger');
  button('Delete').click();
  expect(await answer).toBe(true);
  expect(document.activeElement).toBe(trigger);

  ({ answer } = await ask());
  button('Cancel').click();
  expect(await answer).toBe(false);

  ({ answer } = await ask());
  document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
  expect(await answer).toBe(false);
  expect(document.querySelector('[role="alertdialog"]')).toBeNull();
  expect(document.activeElement).toBe(trigger);
});
