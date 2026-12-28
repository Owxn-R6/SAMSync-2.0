import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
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
