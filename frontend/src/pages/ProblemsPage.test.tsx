import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { Link, MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiJson } from '../api/client';
import { ProblemBadges, ProblemCount, ProblemMatchBanner } from '../components/ProblemBadges';
import { chooseOption, chosenValue } from '../components/chooseOption';
import { forgetListState } from '../hooks/useListState';
import { ProblemDetailPage, ProblemsPage } from './ProblemsPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const perms = { write: true, del: false };
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'CJT', can: (p: string) => (p === 'cases:delete' ? perms.del : perms.write),
    currentUserName: 'Kim Test', isAuthenticatedMode: false }),
}));
vi.mock('../api/client', () => ({ apiJson: vi.fn() }));
const reconnect = vi.hoisted(() => ({ count: 0, notify: () => {} }));
vi.mock('../api/connection', async () => {
  const { useSyncExternalStore } = await import('react');
  return { useReconnectCount: () => useSyncExternalStore((n) => { reconnect.notify = n; return () => {}; }, () => reconnect.count) };
});
const showToast = vi.hoisted(() => vi.fn());
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    users: [{ id: 'u1', fullName: 'Olive Owner', isActive: true }],
    cases: [{ id: 'c9', caseNumber: 'CS009' }],
  }),
}));

const summary = { id: 'p1', title: 'Agents stopped reporting', status: 'Known error', ownerName: 'Olive Owner', product: 'Flexera One',
  caseCount: 3, vendorCaseCount: 1, customerCount: 2, updatedAt: '2026-12-20T10:00:00Z' };
const suggestion = { id: 's1', rule: 'Similar text', label: 'agents inventory reporting', customerCount: 2,
  cases: [{ id: 'c1', caseNumber: 'CS001', accountName: 'Contoso', shortDescription: 'Agents not reporting' },
    { id: 'c2', caseNumber: 'CS002', accountName: 'Fabrikam', shortDescription: 'Inventory agents not reporting' }] };
const detail = { id: 'p1', title: 'Agents stopped reporting', description: '', status: 'Known error', ownerUserId: 'u1', product: 'Flexera One',
  rootCause: '', workaround: 'Restart the beacon', customers: [{ id: 'a1', name: 'Contoso', caseCount: 2 }],
  cases: [{ id: 'c1', caseNumber: 'CS001', accountName: 'Contoso', shortDescription: 'Agents not reporting', state: 'Open', isActive: true }],
  vendorCases: [{ id: 'v1', caseNumber: 'FX100', vendorName: 'Flexera', vendorCaseRef: '0123', state: 'Open', isActive: true }] };

const respond = (path: string) =>
  Promise.resolve(path.startsWith('/problems/suggestions') ? [suggestion] : path.startsWith('/problems/p1') ? detail : [summary]);

const render = async (ui: React.ReactNode, at = '/') => {
  const container = document.body.appendChild(document.createElement('div'));
  const root = createRoot(container);
  await act(async () => root.render(<MemoryRouter initialEntries={[at]}>{ui}</MemoryRouter>));
  return { container, done: () => { act(() => root.unmount()); container.remove(); } };
};
const button = (c: HTMLElement, text: string) => [...c.querySelectorAll('button')].find((b) => b.textContent?.includes(text));

describe('Problems', () => {
  beforeEach(() => {
    Object.assign(perms, { write: true, del: false });
    forgetListState();
    window.localStorage.clear();
    vi.mocked(apiJson).mockReset().mockImplementation((path: string) => respond(path) as never);
  });

  it('lists problems with customer counts and the suggestions to accept or dismiss', async () => {
    const { container, done } = await render(<ProblemsPage />);
    expect(container.querySelector('a[href="/problems/p1"]')?.textContent).toBe('Agents stopped reporting');
    expect(container.textContent).toContain('3 (+1 vendor)');
    expect(container.textContent).toContain('agents inventory reporting · 2 customers');
    expect(container.querySelector('a[href="/cases/c2"]')?.textContent).toBe('CS002');

    await act(async () => button(container, 'Dismiss')!.click());
    expect(apiJson).toHaveBeenCalledWith('/problems/suggestions/s1/dismiss', 'CJT', { method: 'POST' });

    // Adding to an existing problem sends its id
    await act(async () => chooseOption(container.querySelector('#target-s1')!, 'p1'));
    await act(async () => button(container, 'Accept')!.click());
    expect(apiJson).toHaveBeenCalledWith('/problems/suggestions/s1/accept', 'CJT', { method: 'POST', body: { problemId: 'p1' } });
    done();
  });

  it('opens the problem from its customer and case counts', async () => {
    const { container, done } = await render(<ProblemsPage />);
    const link = (name: string) => container.querySelector(`a[aria-label="${name}"]`)!.getAttribute('href');
    // The problem page lists both: 2 customers, and 3 customer cases with 1 vendor case
    expect(link('2 customers affected by Agents stopped reporting — show them')).toBe('/problems/p1');
    expect(link('3 (+1 vendor) — 4 cases linked to Agents stopped reporting — show them')).toBe('/problems/p1');
    done();
  });

  it('narrows to my problems, remembers that, and restores a saved view', async () => {
    const mine = { ...summary, id: 'p2', title: 'Beacon offline', ownerName: 'Kim Test' };
    vi.mocked(apiJson).mockImplementation((path: string) =>
      (path.startsWith('/problems/suggestions') ? Promise.resolve([]) : Promise.resolve([summary, mine])) as never);
    window.localStorage.setItem('samsync_saved_views:local:problems',
      JSON.stringify([{ name: 'Agents', state: { search: 'agents', mineOnly: false, columns: {}, sort: null } }]));
    const titles = (c: HTMLElement) => [...c.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);

    const first = await render(<ProblemsPage />);
    await act(async () => first.container.querySelector<HTMLInputElement>('#my-problems')!.click());
    expect(titles(first.container)).toEqual(['Beacon offline']);
    first.done();

    const { container, done } = await render(<ProblemsPage />);
    expect(titles(container)).toEqual(['Beacon offline']);
    await act(async () => chooseOption(container.querySelector('input[aria-label="Saved views"]')!, 'Agents'));
    expect(titles(container)).toEqual(['Agents stopped reporting']);
    done();
  });

  it('shows no write buttons to a read-only user', async () => {
    perms.write = false;
    const { container, done } = await render(<ProblemsPage />);
    expect(button(container, 'Accept')).toBeUndefined();
    expect(button(container, 'Look again')).toBeUndefined();
    expect(container.querySelector('#new-problem-title')).toBeNull();
    done();
  });

  it('shows the problem with its customers and cases; CJT links a case by number but cannot unlink or delete', async () => {
    const { container, done } = await render(
      <Routes><Route path="/problems/:id" element={<ProblemDetailPage />} /></Routes>, '/problems/p1');
    expect(container.querySelector<HTMLTextAreaElement>('#problem-workaround')?.value).toBe('Restart the beacon');
    expect(chosenValue(container.querySelector('#problem-owner')!)).toBe('u1');
    expect(container.querySelector('a[href="/accounts/a1"]')?.textContent).toBe('Contoso');
    expect(container.textContent).toContain('Flexera 0123');
    expect(button(container, 'Unlink')).toBeUndefined();
    expect(button(container, 'Delete')).toBeUndefined();

    const input = container.querySelector<HTMLInputElement>('#problem-link-case')!;
    await act(async () => {
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
      setter.call(input, 'cs009');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => button(container, 'Link case')!.click());
    expect(apiJson).toHaveBeenCalledWith('/problems/p1/cases', 'CJT', { method: 'POST', body: { caseId: 'c9' } });
    done();
  });

  it('asks in the app before deleting a problem, and deletes only when confirmed', async () => {
    perms.del = true;
    const { container, done } = await render(
      <Routes><Route path="/problems/:id" element={<ProblemDetailPage />} /></Routes>, '/problems/p1');
    const answer = async (text: string) => {
      await act(async () => button(container, 'Delete')!.click());
      const box = document.querySelector<HTMLElement>('[role="alertdialog"]')!;
      expect(box.textContent).toContain('Its cases stay as they are');
      await act(async () => button(box, text)!.click());
      expect(document.querySelector('[role="alertdialog"]')).toBeNull();
    };
    await answer('Cancel');
    expect(apiJson).not.toHaveBeenCalledWith('/problems/p1', 'CJT', { method: 'DELETE' });
    await answer('Delete problem');
    expect(apiJson).toHaveBeenCalledWith('/problems/p1', 'CJT', { method: 'DELETE' });
    done();
  });

  it('marks unsaved edits, discards them, and asks before unlinking a case', async () => {
    perms.del = true;
    const { container, done } = await render(
      <Routes><Route path="/problems/:id" element={<ProblemDetailPage />} /></Routes>, '/problems/p1');
    const save = () => [...container.querySelectorAll('button')].find((b) => b.textContent?.trim() === 'Save')!;
    expect(save().disabled).toBe(true);

    const box = container.querySelector<HTMLTextAreaElement>('#problem-workaround')!;
    const type = (value: string) => act(async () => {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box, value);
      box.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await type('Reinstall');
    expect(container.textContent).toContain('Unsaved Changes');
    expect(save().disabled).toBe(false);
    await act(async () => button(container, 'Discard')!.click());
    expect(box.value).toBe('Restart the beacon');
    expect(container.textContent).not.toContain('Unsaved Changes');

    await type('Reinstall');
    const answer = async (text: string) => {
      await act(async () => button(container, 'Unlink')!.click());
      await act(async () => button(document.querySelector<HTMLElement>('[role="alertdialog"]')!, text)!.click());
    };
    await answer('Cancel');
    expect(apiJson).not.toHaveBeenCalledWith('/problems/p1/cases/c1', 'CJT', expect.anything());
    await answer('Unlink case');
    expect(apiJson).toHaveBeenCalledWith('/problems/p1/cases/c1', 'CJT', { method: 'DELETE', body: undefined });
    // Unlinking keeps the edit that isn't saved yet
    expect(box.value).toBe('Reinstall');
    expect(container.textContent).toContain('Unsaved Changes');
    done();
  });

  it('keeps unsaved edits over a reconnect reload, but not on another problem', async () => {
    let server = detail;
    vi.mocked(apiJson).mockImplementation((path: string) =>
      Promise.resolve(path === '/problems/p2' ? { ...detail, id: 'p2', title: 'Other', workaround: 'None' } : server) as never);
    const { container, done } = await render(
      <Routes><Route path="/problems/:id" element={<><Link to="/problems/p2">Next</Link><ProblemDetailPage /></>} /></Routes>, '/problems/p1');
    const box = () => container.querySelector<HTMLTextAreaElement>('#problem-workaround')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box(), 'Reinstall');
      box().dispatchEvent(new Event('input', { bubbles: true }));
    });

    server = { ...detail, title: 'Renamed by someone else' };
    await act(async () => { reconnect.count += 1; reconnect.notify(); });
    expect(box().value).toBe('Reinstall');
    expect(container.querySelector<HTMLInputElement>('#problem-title')!.value).toBe('Renamed by someone else');
    expect(container.textContent).toContain('Unsaved Changes');

    await act(async () => container.querySelector<HTMLAnchorElement>('a[href="/problems/p2"]')!.click());
    expect(box().value).toBe('None');
    expect(container.textContent).not.toContain('Unsaved Changes');
    done();
  });

  it('keeps the loaded problem when a reload fails, unless it is gone', async () => {
    let answer: () => Promise<unknown> = () => Promise.reject({ status: 0 });
    vi.mocked(apiJson).mockImplementation(() => answer() as never);
    const reload = () => act(async () => { reconnect.count += 1; reconnect.notify(); });
    const { container, done } = await render(
      <Routes><Route path="/problems/:id" element={<ProblemDetailPage />} /></Routes>, '/problems/p1');
    // Nothing was ever loaded
    expect(container.textContent).toContain('Problem not found');

    answer = () => Promise.resolve(detail);
    await reload();
    const box = () => container.querySelector<HTMLTextAreaElement>('#problem-workaround')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box(), 'Reinstall');
      box().dispatchEvent(new Event('input', { bubbles: true }));
    });

    answer = () => Promise.reject({ status: 500 });
    await reload();
    expect(box().value).toBe('Reinstall');
    expect(showToast).toHaveBeenCalledWith("The problem couldn't be refreshed.", 'error');

    answer = () => Promise.reject({ status: 404 });
    await reload();
    expect(container.textContent).toContain('Problem not found');
    done();
  });

  it('badges a linked case and counts open problems on the customer page', async () => {
    const { container, done } = await render(<><ProblemBadges caseId="c1" /><ProblemCount accountId="a1" /></>);
    expect(apiJson).toHaveBeenCalledWith('/problems?caseId=c1', 'CJT');
    expect(apiJson).toHaveBeenCalledWith('/problems?accountId=a1', 'CJT');
    expect(container.textContent).toContain('Part of problem Agents stopped reporting');
    expect(container.textContent).toContain('Part of 1 open problem');
    done();
  });

  it('shows "looks like problem" on a case and links only when a person says so', async () => {
    const match = { id: 's9', rule: 'Looks like problem', label: 'Agents stopped reporting', problemId: 'p1', alsoSeenAt: 3 };
    vi.mocked(apiJson).mockImplementation((path: string) =>
      Promise.resolve(path.startsWith('/problems/suggestions?') ? [match] : { problemId: 'p1' }) as never);
    const { container, done } = await render(<ProblemMatchBanner caseId="c1" />);
    expect(apiJson).toHaveBeenCalledWith('/problems/suggestions?caseId=c1', 'CJT');
    expect(container.textContent).toContain('Looks like problem Agents stopped reporting. Also seen at 3 customers');
    expect(apiJson).toHaveBeenCalledTimes(1);
    await act(async () => button(container, 'Link to this problem')!.click());
    expect(apiJson).toHaveBeenCalledWith('/problems/suggestions/s9/accept', 'CJT', { method: 'POST', body: {} });
    expect(container.textContent).toBe('');
    done();
  });
});
