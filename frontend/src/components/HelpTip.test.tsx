// @vitest-environment jsdom
import axe from 'axe-core';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { expect, it, vi } from 'vitest';
import { AccountIntelligenceTab } from '../pages/account/AccountIntelligenceTab';
import { Account } from '../types';
import { HelpTip } from './HelpTip';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ notes: [], users: [] }) }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin' }) }));
vi.mock('./CommentThread', () => ({ CommentThread: () => null }));
vi.mock('./PersonPicker', () => ({ PersonPicker: ({ id }: { id: string }) => <input id={id} /> }));
vi.mock('../api/client', () => ({ fetchWithFallback: () => Promise.resolve({ data: [] }) }));

async function render(ui: React.ReactNode) {
  const host = document.body.appendChild(document.createElement('div'));
  const root = createRoot(host);
  await act(async () => root.render(ui));
  return { host, done: () => act(async () => { root.unmount(); host.remove(); }) };
}
const press = (el: Element) => act(async () => void el.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })));

it('opens on a click or tap, describes the button, and closes on Escape or a click elsewhere', async () => {
  const { host, done } = await render(<main><HelpTip field="slaPolicy" /></main>);
  const button = host.querySelector('button')!;
  const tip = document.getElementById(button.getAttribute('aria-describedby')!)!;
  expect(button.getAttribute('aria-label')).toBe('What is SLA Policy?');
  expect(tip.getAttribute('role')).toBe('tooltip');
  expect(tip.hidden).toBe(true);
  await act(async () => button.click());
  expect(tip.hidden).toBe(false);
  expect(button.getAttribute('aria-expanded')).toBe('true');
  expect((await axe.run(host, { rules: { 'color-contrast': { enabled: false } } })).violations).toEqual([]);

  // Escape closes the help alone: a dialog or drawer behind it never hears the key
  const behind = vi.fn();
  document.addEventListener('keydown', behind, true);
  await press(button);
  expect(tip.hidden).toBe(true);
  expect(behind).not.toHaveBeenCalled();
  await press(button);
  expect(behind).toHaveBeenCalled();
  document.removeEventListener('keydown', behind, true);

  await act(async () => button.click());
  await act(async () => void document.body.dispatchEvent(new Event('pointerdown', { bubbles: true })));
  expect(tip.hidden).toBe(true);
  await done();
});

it("the customer's key fields have help, outside their labels so their names don't change", async () => {
  const account = { id: 'a1', vendors: '' } as Account;
  const { host, done } = await render(<AccountIntelligenceTab accountId="a1" draft={account} patch={() => {}} canWrite />);
  for (const [id, name] of [['acc-analyst', 'Analyst Aligned'], ['acc-sam-support', 'SAM Support'], ['acc-l3', 'L3 Escalation'], ['acc-managed-service-type', 'Managed Service Type'], ['acc-sla-policy', 'SLA Policy']]) {
    expect(host.querySelector(`label[for="${id}"]`)!.textContent).toBe(name);
    expect(host.querySelector(`button[aria-label="What is ${name}?"]`)).not.toBeNull();
  }
  await done();
});
