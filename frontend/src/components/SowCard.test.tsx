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
let roleName = 'Consultant';
const refreshWork = vi.fn();
const confirm = vi.fn(async () => true);
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: roleName, can: () => canWrite }) }));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ refreshWork }) }));
vi.mock('./confirmDialog', () => ({ confirmDialog: () => confirm() }));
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
    roleName = 'Consultant';
    answer = full;
    apiJson.mockClear();
    refreshWork.mockClear();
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

  const required = { projectId: 'p1', contacts, required: true, version: 1, locked: false, override: null, suggested: null, lines: [] as SowLine[] };
  const items = [line('r1', 'Agreed', { itemType: 'Platform', item: 'Snow Atlas', version: 1 })];
  const posts = () => apiJson.mock.calls.filter((c) => (c[2] as { method?: string })?.method === 'POST');

  it('saves a required SOW with no contact or signature, prefilled from the document', async () => {
    answer = { ...required, suggested: { platforms: ['Snow Atlas'], sso: 'Entra ID', connectors: ['AWS'] } };
    const { container, button, type, submit, unmount } = await render();
    expect(container.textContent).toContain('Not signed');
    await act(async () => button('Add the SOW')!.click());
    expect(container.textContent).toContain('filled in from the SOW document');
    expect(container.querySelector('#sow-who')).toBeNull();
    await type('#sow-extenders', '2');
    await submit();
    expect(sent().map((l) => [l.kind, l.itemType, l.item ?? l.quantity, l.agreedByContactId])).toEqual([
      ['Agreed', 'Platform', 'Snow Atlas', null], ['Agreed', 'SSO', 'Entra ID', null], ['Agreed', 'Extenders', 2, null], ['Agreed', 'Connector', 'AWS', null],
    ]);
    expect(refreshWork).toHaveBeenCalled();
    unmount();
  });

  it('marks a created SOW as signed, asking who and when', async () => {
    answer = { ...required, lines: items };
    const { container, button, type, submit, unmount } = await render();
    expect(container.textContent).toContain('Snow Atlas');
    expect(button('Add an item')).toBeDefined();
    expect(button('Agreed later')).toBeUndefined();
    await act(async () => button('Mark as signed')!.click());
    await type('#sow-on', '2026-01-12');
    await submit();
    expect(sent()).toEqual([{ kind: 'Signed', happenedOn: '2026-01-12', agreedByContactId: 'c1' }]);
    unmount();
  });

  it('only lets a locked SOW be signed off or started again, after a confirm', async () => {
    answer = { ...required, locked: true, lines: [...items, line('r2', 'Signed', { version: 1 })] };
    const { container, button, unmount } = await render();
    expect(container.textContent).toContain("this version can't be changed");
    expect([button('Agreed later'), button('Not included'), button('Take back Agreed Snow Atlas'), button('Take back Signed')]).toEqual([undefined, undefined, undefined, undefined]);
    expect(button('Work signed off')).toBeDefined();
    confirm.mockResolvedValueOnce(false);
    await act(async () => button('Start a new version')!.click());
    expect(posts()).toEqual([]);
    await act(async () => button('Start a new version')!.click());
    expect(posts()[0][0]).toBe('/consultancy/p1/sow/versions');
    expect(refreshWork).toHaveBeenCalled();
    unmount();
  });

  it('shows only the current version in the scope, and numbers the history', async () => {
    answer = { ...required, version: 2, lines: [...items, line('r3', 'Agreed', { itemType: 'Connector', item: 'Jira', version: 2 })] };
    const { container, unmount } = await render();
    const [now, past] = [...container.querySelectorAll('.card')].map((c) => c.textContent!);
    expect(now).toContain('Jira');
    expect(now).not.toContain('Snow Atlas');
    expect(past).toContain('Version');
    expect(past).toContain('Snow Atlas');
    unmount();
  });

  it('lets an Admin or Lead, and nobody else, go ahead without a signature, with a reason', async () => {
    answer = required;
    const other = await render();
    expect(other.button('Go ahead without this')).toBeUndefined();
    other.unmount();
    roleName = 'Lead';
    const { button, type, submit, unmount } = await render();
    await act(async () => button('Go ahead without this')!.click());
    await type('[aria-label="Why go ahead without a signed SOW"]', 'Order is in');
    await submit();
    expect(posts()[0][0]).toBe('/consultancy/p1/sow/override');
    expect((posts()[0][2] as { body: unknown }).body).toEqual({ reason: 'Order is in' });
    unmount();
  });

  it('says who went ahead without it, and why', async () => {
    answer = { ...required, override: { by: 'Ada Lead', at: '2026-02-01T09:00:00Z', reason: 'Order is in' } };
    const { container, unmount } = await render();
    expect(container.textContent).toContain('Ada Lead chose to go ahead without a signed SOW');
    expect(container.textContent).toContain('Order is in');
    unmount();
  });
});

describe('SOW card hours (#781)', () => {
  const defaultHours = { Platform: 4, SSO: 1, Connector: 1, Extenders: 1, Other: 1 };
  beforeEach(() => {
    canWrite = true;
    roleName = 'Consultant';
    apiJson.mockClear();
  });

  it('sends the hours per item, prefilled with the default', async () => {
    answer = { projectId: 'p1', contacts, lines: [], required: true, defaultHours, totalHours: 2 };
    const { container, button, type, submit, unmount } = await render();
    await act(async () => button('Add the SOW')!.click());
    await type('#sow-platforms', 'Atlas');
    await type('#sow-extenders', '3');
    await type('#sow-connectors', 'AWS');
    expect(container.querySelector<HTMLInputElement>('#sow-hours-Platform-atlas')!.value).toBe('4');
    await type('#sow-hours-Platform-atlas', '6.5');
    await type('#sow-hours-Extenders-', '2');
    await submit();
    expect(sent().map((l) => [l.itemType, l.hours])).toEqual([['Platform', 6.5], ['Extenders', 2], ['Connector', 1]]);
    unmount();
  });

  it('shows the total in hours and days, and that the customer only sees the total', async () => {
    answer = { projectId: 'p1', contacts, required: true, defaultHours, totalHours: 24, lines: [line('l1', 'Agreed', { itemType: 'Extenders', quantity: 3, hours: 2 })] };
    const { container, unmount } = await render();
    expect(container.textContent).toContain('Total time: 24 h (3.2 days)');
    expect(container.textContent).toContain('The customer only sees the total.');
    expect(container.textContent).toContain('2 h each');
    unmount();
  });

  it('has no hours boxes or total on a server without them', async () => {
    answer = { projectId: 'p1', contacts, required: true, lines: [] };
    const { container, button, type, unmount } = await render();
    await act(async () => button('Add the SOW')!.click());
    await type('#sow-platforms', 'Atlas');
    expect(container.textContent).not.toContain('Hours for');
    expect(container.textContent).not.toContain('Total time');
    unmount();
  });
});
