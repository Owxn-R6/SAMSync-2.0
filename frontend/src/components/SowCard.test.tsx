import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SowLine } from './SowCard';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const line = (id: string, kind: SowLine['kind'], more: Partial<SowLine> = {}): SowLine => ({
  id, kind, itemType: '', item: '', quantity: null, reason: '', happenedOn: '2026-01-12', takesBackId: null, recordedAt: '2026-01-13T09:00:00Z', agreedBy: 'Alex Doe', recordedBy: 'Ada Consultant', takenBack: false, ...more,
});
const contacts = [{ id: 'c1', fullName: 'Alex Doe' }];
const full = {
  projectId: 'p1', contacts,
  lines: [
    line('l1', 'Signed'), line('l2', 'Agreed', { itemType: 'Devices', quantity: 1200 }), line('l3', 'Agreed', { itemType: 'Connector', item: 'AWS' }), line('l4', 'Not included', { itemType: 'Other', item: 'Oracle scanning' }),
    line('l5', 'Left out', { itemType: 'Connector', item: 'aws', reason: 'They asked to leave it for later' }), line('l6', 'Added', { itemType: 'Connector', item: 'Jira', takenBack: true }), line('l7', 'Taken back', { takesBackId: 'l6', reason: 'Wrong project' }),
  ],
};
let answer: unknown = full;
const apiJson = vi.fn<(...args: unknown[]) => Promise<unknown>>(async () => answer);
vi.mock('../api/client', () => ({ apiJson: (...args: unknown[]) => apiJson(...args) }));
let canWrite = true;
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant', can: () => canWrite }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

const { SowCard } = await import('./SowCard');

async function render() {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<SowCard projectId="p1" />));
  const button = (name: string) => [...container.querySelectorAll('button')].find((b) => b.textContent === name || b.getAttribute('aria-label') === name);
  const type = async (selector: string, value: string) => {
    const el = container.querySelector(selector) as HTMLInputElement | HTMLTextAreaElement;
    await act(async () => {
      Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value')!.set!.call(el, value);
      el.dispatchEvent(new Event('input', { bubbles: true }));
    });
  };
  const submit = () => act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
  return { container, button, type, submit, unmount: () => act(() => root.unmount()) };
}
const sent = () => (apiJson.mock.calls.find((c) => (c[2] as { method?: string })?.method === 'POST')?.[2] as { body: { lines: Record<string, unknown>[] } }).body.lines;

describe('SOW card', () => {
  beforeEach(() => {
    canWrite = true;
    answer = full;
    apiJson.mockClear();
  });

  it('says what was agreed, what was left out and why, and keeps what was taken back', async () => {
    const { container, button, unmount } = await render();
    const [now, past] = [...container.querySelectorAll('.card')].map((c) => c.textContent!);
    expect(now).toContain('1,200 devices');
    expect(now).toContain('Left out: They asked to leave it for later');
    expect(now).toContain('Oracle scanning');
    expect(now).not.toContain('Jira');
    expect(past).toContain('Jira (taken back)');
    expect(past).toContain('Wrong project');
    expect(past).toContain('Ada Consultant');
    expect(container.textContent).not.toMatch(/delete|edit/i);
    // The signature holds the rest up, so it goes last. A line that was taken back can't be again
    expect([button('Take back Signed'), button('Take back Added Jira')]).toEqual([undefined, undefined]);
    unmount();
  });

  it('sends a whole new SOW as one list, each name once', async () => {
    answer = { projectId: 'p1', contacts, lines: [] };
    const { button, type, submit, container, unmount } = await render();
    await act(async () => button('Add what they agreed to')!.click());
    await submit();
    expect(container.textContent).toContain('Add at least one thing');
    await type('#sow-devices', '1200');
    await type('#sow-connectors', ' Microsoft 365 \n\nAWS\naws');
    await type('#sow-not', 'Oracle scanning');
    await type('#sow-on', '2026-01-12');
    await submit();
    expect(sent().map((l) => [l.kind, l.itemType, l.item ?? l.quantity])).toEqual([
      ['Signed', undefined, undefined], ['Agreed', 'Devices', 1200], ['Agreed', 'Connector', 'Microsoft 365'], ['Agreed', 'Connector', 'AWS'], ['Not included', 'Other', 'Oracle scanning'],
    ]);
    expect(sent().every((l) => l.happenedOn === '2026-01-12' && l.agreedByContactId === 'c1')).toBe(true);
    unmount();
  });

  it('takes a line back with a reason, instead of deleting it', async () => {
    const { button, type, submit, unmount } = await render();
    await act(async () => button('Take back Agreed AWS')!.click());
    await type('[aria-label="Why it\'s being taken back"]', 'Typed twice');
    await submit();
    expect(sent()).toEqual([expect.objectContaining({ kind: 'Taken back', takesBackId: 'l3', reason: 'Typed twice' })]);
    unmount();
  });

  it("can only be read by somebody who can't change projects", async () => {
    canWrite = false;
    const { container, unmount } = await render();
    expect(container.querySelectorAll('button').length).toBe(0);
    expect(container.textContent).toContain('1,200 devices');
    unmount();
  });

  it("says so when it can't be loaded, instead of saying nothing was agreed", async () => {
    answer = [];
    const { container, unmount } = await render();
    expect(container.textContent).toContain("couldn't be loaded");
    expect(container.textContent).not.toContain('Nothing has been added');
    unmount();
  });
});
