import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ScheduledJob, ScheduledJobsPage } from './ScheduledJobsPage';

const confirm = vi.hoisted(() => vi.fn<(o: { title: string; message?: string }) => Promise<boolean>>());
vi.mock('../utils/confirmDialog', () => ({ confirmDialog: confirm }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const job = (over: Partial<ScheduledJob>): ScheduledJob => ({
  key: 'orbit.stored-readings', name: 'Health scores', owner: 'ORBIT', schedule: 'Every 15 minutes', description: 'Scores readings.',
  lastRunAt: null, lastResult: null, lastMessage: null, nextRunAt: null, running: false, cannotRun: null, ...over,
});
const jobs = [
  job({ lastResult: 'Failed', lastMessage: 'ORBIT couldn\'t finish.' }),
  job({ key: 'rule:1', name: 'Escalations', running: true }),
  job({ key: 'job:flexera-cases', name: 'Flexera cases', cannotRun: 'Runs only in Azure.' }),
];

const run = { id: 'r1', jobName: 'nightly-retention', targetApp: 'samsync', triggerSource: 'Schedule', status: 'Succeeded', startedAt: '2026-12-01T02:30:00Z', summaryJson: '{}' };

let root: Root;
let posts: string[];
let runAnswer: Response;

async function show() {
  posts = [];
  vi.stubGlobal('fetch', vi.fn((path: string, init: RequestInit = {}) => {
    if (init.method === 'POST') { posts.push(path); return Promise.resolve(runAnswer); }
    const body = path.endsWith('/api/automation/overview') ? { runs: [run], watermarks: [] } : jobs;
    return Promise.resolve(new Response(JSON.stringify(body), { status: 200 }));
  }));
  const toast = vi.fn();
  const host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  await act(async () => root.render(<MemoryRouter><ScheduledJobsPage onToast={toast} /></MemoryRouter>));
  return { host, toast };
}
const button = (host: HTMLElement, name: string) => host.querySelector<HTMLButtonElement>(`button[aria-label="Run now: ${name}"]`)!;

afterEach(() => { act(() => root.unmount()); vi.unstubAllGlobals(); document.body.innerHTML = ''; });

it('lists each job with its last result, and only offers Run now where it can start', async () => {
  const { host } = await show();
  expect(host.textContent).toContain('Failed');
  expect(host.textContent).toContain('ORBIT couldn\'t finish.');
  expect(button(host, 'Health scores').disabled).toBe(false);
  expect(button(host, 'Escalations').disabled).toBe(true); // running now
  expect(button(host, 'Flexera cases').disabled).toBe(true);
  expect(button(host, 'Flexera cases').title).toBe('Runs only in Azure.');
});

it('asks before running, and says what the API answered', async () => {
  runAnswer = new Response(JSON.stringify({ message: 'Asked. ORBIT starts it within a minute.' }), { status: 202 });
  const { host, toast } = await show();
  confirm.mockResolvedValue(false);
  await act(async () => button(host, 'Health scores').click());
  expect(posts).toEqual([]);

  confirm.mockResolvedValue(true);
  await act(async () => button(host, 'Health scores').click());
  expect(posts).toEqual(['/api/scheduled-jobs/orbit.stored-readings/run']);
  expect(toast).toHaveBeenCalledWith('Asked. ORBIT starts it within a minute.');
});

it('shows a refusal, such as already running, as an error', async () => {
  confirm.mockResolvedValue(true);
  runAnswer = new Response(JSON.stringify({ error: "It's already running, or a run is about to start." }), { status: 409 });
  const { host, toast } = await show();
  await act(async () => button(host, 'Health scores').click());
  expect(toast).toHaveBeenCalledWith("It's already running, or a run is about to start.", 'error');
});

it('has a Jobs tab and a Run history tab', async () => {
  const { host } = await show();
  const tabs = [...host.querySelectorAll<HTMLButtonElement>('[role=tab]')];
  expect(tabs.map((t) => t.textContent)).toEqual(['Jobs', 'Run history']);
  expect(host.textContent).not.toContain('nightly-retention');

  await act(async () => tabs[1].click());
  expect(host.textContent).toContain('Recent Job Executions');
  expect(host.textContent).toContain('nightly-retention');
  expect(host.textContent).toContain('No watermarks recorded.');
  expect(button(host, 'Health scores')).toBeNull();
});

const answer = (body: unknown, status = 200) => Promise.resolve(new Response(JSON.stringify(body), { status }));
const tick = (ms: number) => act(async () => { await vi.advanceTimersByTimeAsync(ms); });
const tab = (host: HTMLElement, at: number) => act(async () => host.querySelectorAll<HTMLButtonElement>('[role=tab]')[at].click());
const retry = (host: HTMLElement) => [...host.querySelectorAll('button')].find((b) => b.textContent === 'Retry')!;

async function mount(fetch: (path: string, init?: RequestInit) => Promise<Response>, at = '/') {
  const stub = vi.fn(fetch);
  vi.stubGlobal('fetch', stub);
  const toast = vi.fn();
  const host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  await act(async () => root.render(<MemoryRouter initialEntries={[at]}><ScheduledJobsPage onToast={toast} /></MemoryRouter>));
  return { host, toast, stub };
}

describe('polling', () => {
  beforeEach(() => { vi.useFakeTimers(); });
  afterEach(() => { vi.useRealTimers(); });

  it('re-fetches every 5 s while a job is running, pauses off the tab, and stops when none are', async () => {
    let running = true;
    const { host, stub } = await mount((path) => answer(path.endsWith('overview') ? { runs: [], watermarks: [] } : [job({ running })]));
    const loads = () => stub.mock.calls.filter(([p]) => String(p).endsWith('/api/scheduled-jobs')).length;
    expect(loads()).toBe(1);
    await tick(5000);
    expect(loads()).toBe(2);

    await tab(host, 1);
    await tick(20000);
    expect(loads()).toBe(2);

    await tab(host, 0);
    running = false;
    await tick(5000);
    expect(loads()).toBe(3);
    expect(host.textContent).not.toContain('Running');
    await tick(20000);
    expect(loads()).toBe(3);
  });

  it('toasts once per run of failed polls, stops after 5, and Retry starts it again', async () => {
    let ok = true;
    const { host, toast, stub } = await mount(() => (ok ? answer([job({ running: true })]) : answer({ error: 'Database is away.' }, 500)));
    ok = false;
    for (let i = 0; i < 5; i++) await tick(5000);
    expect(stub).toHaveBeenCalledTimes(6);
    expect(toast).toHaveBeenCalledTimes(1);
    await tick(20000);
    expect(stub).toHaveBeenCalledTimes(6);
    expect(retry(host)).toBeDefined();

    ok = true;
    await act(async () => retry(host).click());
    await tick(5000);
    expect(stub).toHaveBeenCalledTimes(8);
    expect(retry(host)).toBeUndefined();

    ok = false;
    await tick(10000);
    expect(toast).toHaveBeenCalledTimes(2);
  });

  it('does not poll when idle, and after Run now polls until the run is done', async () => {
    confirm.mockResolvedValue(true);
    let running = false;
    const { host, stub } = await mount((_path, init) => (init?.method === 'POST' ? answer({}, 202) : answer([job({ running })])));
    await tick(20000);
    expect(stub).toHaveBeenCalledTimes(1);

    await act(async () => button(host, 'Health scores').click()); // POST, then an immediate load that doesn't show it yet
    running = true;
    await tick(5000);
    expect(host.textContent).toContain('Running');
    running = false;
    await tick(5000);
    expect(host.textContent).not.toContain('Running');
    const calls = stub.mock.calls.length;
    await tick(20000);
    expect(stub).toHaveBeenCalledTimes(calls);
  });
});

it.each([['jobs', '/', 'Health scores'], ['run history', '/?tab=history', 'nightly-retention']])(
  '%s: shows Loading, then an error row whose Retry loads it', async (_name, at, loaded) => {
    let release!: (r: Response) => void;
    let ok = false;
    const { host, toast } = await mount((path) => {
      if (ok) return answer(path.endsWith('overview') ? { runs: [run], watermarks: [] } : jobs);
      // The jobs list is also fetched behind the history tab, so only the tab under test is held
      return path.endsWith('overview') === at.includes('history') ? new Promise<Response>((r) => { release = r; }) : answer(jobs);
    }, at);
    expect(host.textContent).toContain('Loading…');

    await act(async () => release(new Response(JSON.stringify({ error: 'Database is away.' }), { status: 503 })));
    expect(host.textContent).not.toContain('Loading…');
    expect(host.textContent).not.toContain('No watermarks recorded.');
    expect(toast).toHaveBeenCalledWith('Database is away.', 'error');

    ok = true;
    await act(async () => retry(host).click());
    expect(host.textContent).toContain(loaded);
    expect(retry(host)).toBeUndefined();
  });
