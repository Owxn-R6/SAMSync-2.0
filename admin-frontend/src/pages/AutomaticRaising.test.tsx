import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AccountOption, PlatformConnection } from '../types';
import { AutomaticRaising } from './AutomaticRaising';
import { AutoRaise, KINDS, summaryOf } from './autoRaise';
import { ConnectionsPage } from './ConnectionsPage';
import { foundMessage, missingCodes } from './foundCodes';
import { ServiceNowCodes } from './ServiceNowCodes';

const confirm = vi.hoisted(() => vi.fn<(o: { title: string; message?: string }) => Promise<boolean>>());
vi.mock('../utils/confirmDialog', () => ({ confirmDialog: confirm }));

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const accounts: AccountOption[] = ['Alpha Ltd', 'Beta Ltd', 'Gamma Ltd', 'Delta Ltd'].map((name, i) => ({ id: `a${i + 1}`, name, code: null }));
const settings = (over: Partial<AutoRaise> = {}): AutoRaise => ({
  isOn: false,
  switchedOnAt: null,
  switchedOnBy: null,
  allCustomers: true,
  accountIds: [],
  includeAmber: false,
  kinds: KINDS.map((k) => k.key),
  readingsBeforeRaising: 2,
  maxPerCustomerPerDay: 2,
  maxPerDay: 10,
  most: { readings: 10, perCustomer: 10, perDay: 50 },
  ...over,
});
const connection = (over: Partial<PlatformConnection> = {}) => ({ id: 'c1', displayName: 'ServiceNow', platformType: 'ServiceNow', isEnabled: true, ...over }) as PlatformConnection;

let root: Root;
let calls: { path: string; method: string; body: unknown }[];

// Answers each call the way the API would, from what the test says is saved
function serve(answer: (path: string, method: string, body: unknown) => unknown) {
  calls = [];
  vi.stubGlobal(
    'fetch',
    vi.fn((path: string, init: RequestInit = {}) => {
      const method = init.method ?? 'GET';
      const body = init.body ? JSON.parse(init.body as string) : undefined;
      calls.push({ path, method, body });
      const said = answer(path, method, body);
      return Promise.resolve(said instanceof Response ? said : new Response(JSON.stringify(said), { status: 200 }));
    })
  );
}

async function show(el: React.ReactElement, at = '/') {
  const host = document.createElement('div');
  document.body.appendChild(host);
  root = createRoot(host);
  await act(async () => root.render(<MemoryRouter initialEntries={[at]}>{el}</MemoryRouter>));
  return host;
}
const button = (host: HTMLElement, words: string) => [...host.querySelectorAll('button')].find((b) => b.textContent?.includes(words));
const click = (el: Element | null | undefined) => act(async () => (el as HTMLElement).click());
const box = (host: HTMLElement, words: string) => [...host.querySelectorAll('label')].find((l) => l.textContent?.includes(words))!.querySelector('input')!;

beforeEach(() => void confirm.mockReset().mockResolvedValue(true));
afterEach(() => {
  act(() => root?.unmount());
  vi.unstubAllGlobals();
  document.body.innerHTML = '';
});

describe('automatic raising (issue #21)', () => {
  it('is off to start with, says nothing is sent, and says what it would do', async () => {
    serve(() => settings());
    const host = await show(<AutomaticRaising connection={connection()} accounts={accounts} showName={false} />);
    expect(host.querySelector('.pill')?.textContent).toBe('Off');
    expect(host.textContent).toContain('Sending to ServiceNow is switched off');
    expect(host.querySelector('a')?.getAttribute('href')).toBe('/connections?tab=operations');
    expect(host.textContent).toContain('ORBIT raises a case for any customer when a new red problem shows up, once ORBIT has seen it in 2 readings in a row. At most 2 a day for one customer and 10 a day in total.');
    expect(button(host, 'Stop')).toBeUndefined();
  });

  it('asks before turning on, and does nothing if the answer is no', async () => {
    serve((_, method) => (method === 'POST' ? settings({ isOn: true, switchedOnAt: '2026-12-23T10:00:00Z', switchedOnBy: 'Sam Taylor' }) : settings()));
    confirm.mockResolvedValue(false);
    const host = await show(<AutomaticRaising connection={connection()} accounts={accounts} showName={false} />);
    await click(button(host, 'Turn on'));
    expect(confirm.mock.calls[0][0].message).toContain('At most 2 a day for one customer');
    expect(calls).toHaveLength(1);

    confirm.mockResolvedValue(true);
    await click(button(host, 'Turn on'));
    expect(calls[1]).toMatchObject({ path: '/api/connections/c1/auto-raise/on', method: 'POST' });
    expect(host.querySelector('.pill')?.textContent).toBe('On');
    expect(host.textContent).toContain('switched on by Sam Taylor');
  });

  it('stops straight away, without asking and without losing unsaved choices', async () => {
    const on = settings({ isOn: true, switchedOnAt: '2026-12-23T10:00:00Z' });
    serve((path) => (path.endsWith('/off') ? { ...on, isOn: false } : on));
    const host = await show(<AutomaticRaising connection={connection()} accounts={accounts} showName={false} />);
    await click(box(host, 'Red and amber'));
    await click(button(host, 'Stop automatic raising'));
    expect(confirm).not.toHaveBeenCalled();
    expect(calls[1]).toMatchObject({ path: '/api/connections/c1/auto-raise/off', method: 'POST' });
    expect(host.querySelector('.pill')?.textContent).toBe('Off');
    expect(box(host, 'Red and amber').checked).toBe(true);
  });

  it('must be saved before it can be turned on, and saves only the choices', async () => {
    serve((_, method, body) => (method === 'PUT' ? { ...settings(), ...(body as object) } : settings()));
    const host = await show(<AutomaticRaising connection={connection()} accounts={accounts} showName={false} />);
    await click(box(host, 'Only the ones I choose'));
    expect(host.textContent).toContain('Nothing would be raised: no customer is chosen.');
    await click(box(host, 'Beta Ltd'));
    await click(box(host, 'No new inventory scans'));
    expect(button(host, 'Turn on')!.disabled).toBe(true);
    expect(host.textContent).toContain('Save your choices first.');

    await click(button(host, 'Save choices'));
    expect(confirm).not.toHaveBeenCalled(); // off, so nothing starts
    expect(calls[1]).toEqual({
      path: '/api/connections/c1/auto-raise',
      method: 'PUT',
      body: { allCustomers: false, accountIds: ['a2'], includeAmber: false, kinds: ['extender', 'extender-release', 'connector', 'agents', 'coverage'], readingsBeforeRaising: 2, maxPerCustomerPerDay: 2, maxPerDay: 10 },
    });
    expect(button(host, 'Turn on')!.disabled).toBe(false);
  });

  it('asks before changing it while it is on, and shows what the server refused', async () => {
    const on = settings({ isOn: true, switchedOnAt: '2026-12-23T10:00:00Z' });
    serve((_, method) => (method === 'PUT' ? new Response(JSON.stringify({ error: 'The most in a day must be 1 to 50.' }), { status: 400 }) : on));
    const host = await show(<AutomaticRaising connection={connection()} accounts={accounts} showName={false} />);
    await click(box(host, 'Red and amber'));
    await click(button(host, 'Save choices'));
    expect(confirm).toHaveBeenCalledOnce();
    expect(host.querySelector('[role=alert]')?.textContent).toContain('must be 1 to 50');
    expect(host.querySelector('.pill')?.textContent).toBe('On');
  });

  it("can't be turned on while its connection is switched off", async () => {
    serve(() => settings());
    const host = await show(<AutomaticRaising connection={connection({ isEnabled: false })} accounts={accounts} showName />);
    expect(button(host, 'Turn on')!.disabled).toBe(true);
    expect(host.textContent).toContain('Automatic raising · ServiceNow');
  });

  it('offers nothing to save or turn on when the settings did not load', async () => {
    serve(() => new Response('{}', { status: 500 }));
    const host = await show(<AutomaticRaising connection={connection()} accounts={accounts} showName={false} />);
    expect(host.querySelector('[role=alert]')).not.toBeNull();
    expect(host.querySelector('button')).toBeNull();
  });

  it('sums up the choices in one line', () => {
    const chosen = (ids: string[], over: Partial<AutoRaise> = {}) => summaryOf(settings({ allCustomers: false, accountIds: ids, ...over }), accounts);
    expect(chosen(['a1', 'a2'], { includeAmber: true, kinds: ['connector', 'arriving'], readingsBeforeRaising: 1 })).toBe(
      'ORBIT raises a case for Alpha Ltd or Beta Ltd when a new red or amber problem shows up (failing connectors and no new scans), the first time ORBIT sees it. At most 2 a day for one customer and 10 a day in total.'
    );
    expect(chosen(['a1', 'a2', 'a3', 'a4'])).toContain('any of 4 chosen customers');
    expect(chosen(['gone'])).toContain('no customer is chosen');
    expect(summaryOf(settings({ kinds: [] }), accounts)).toContain('no kind of problem is chosen');
    expect(summaryOf(settings({ kinds: ['extender-release'] }), accounts)).toContain('always amber');
  });
});

describe('the not sent list', () => {
  it('says which names had no single match in ServiceNow, and which ones ORBIT raised by itself', async () => {
    const job = (id: string, payload: object) => ({ id, connectionId: 'c1', platformType: 'ServiceNow', sourceApp: 'orbit', operation: 'Create', status: 'NotSent', payloadJson: JSON.stringify(payload), retryCount: 0, maxRetries: 5 });
    serve((path) =>
      path.includes('outbound-jobs')
        ? { jobs: [job('j1', { assignment_group: 'SAM Technical', not_matched: 'assignment_group, contact' }), job('j2', { assignment_group: 'b1', raised_automatically: 'true' })] }
        : { connections: [], accounts: [], datasets: [], logs: [], mappings: [] }
    );
    const host = await show(<ConnectionsPage onToast={() => undefined} />, '/connections?tab=operations');
    expect(host.textContent!.split('No single match in ServiceNow, so the name was kept: assignment_group, contact')).toHaveLength(2);
    expect(host.textContent!.split('No single match in ServiceNow')).toHaveLength(2);
    expect(host.textContent).not.toContain('No assignment group: none');
    expect(host.textContent!.split('Raised automatically by ORBIT')).toHaveLength(2);
  });
});

describe('fill in from ServiceNow', () => {
  const open = { field: 'state', label: 'Open', code: '10' };
  const high = { field: 'priority', label: '2 - High', code: '2' };

  it('adds only what is missing, changes nothing already there, and saves nothing', async () => {
    serve((path) => (path.endsWith('/found') ? { mappings: [high, open], unclear: ['state: Closed'], cases: 4 } : { mappings: [{ field: 'state', label: 'open', code: '99' }] }));
    const host = await show(<ServiceNowCodes onSaved={() => undefined} />);
    await click(button(host, 'Fill in from ServiceNow'));
    const typed = [...host.querySelectorAll<HTMLInputElement>('tbody input:not([role="combobox"])')].map((i) => i.value);
    expect(typed).toEqual(['open', '99', '2 - High', '2']);
    expect(host.querySelector('[role=status]')?.textContent).toBe(
      'Added 1 code from ServiceNow. Check them, then press Save codes to keep them. Left out because ServiceNow has more than one code for it: state: Closed.'
    );
    expect(calls.every((c) => c.method === 'GET')).toBe(true);

    await click(button(host, 'Fill in from ServiceNow'));
    expect(host.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(host.querySelector('[role=status]')?.textContent).toContain('Nothing to add');
  });

  it('keeps the same label in another field apart, and says when there are no cases yet', () => {
    expect(missingCodes([{ field: 'priority', label: 'Open', code: '1' }], [open])).toEqual([open]);
    expect(foundMessage(0, { mappings: [], unclear: [], cases: 0 })).toContain('No ServiceNow cases');
  });
});
