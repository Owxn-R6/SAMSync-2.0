import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SnowAtlasCard } from './SnowAtlasCard';
import { atlasTime } from './snowAtlas';
import { SnowAtlasReading, SnowAtlasSummary } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// The no-connection message asks who is signed in (AdminConsoleLink.test.tsx covers the link)
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant' }) }));

const reading: SnowAtlasReading = {
  checkedAt: '2026-12-16T07:00:00Z',
  total: 1000,
  reporting: 905,
  reportingDays: 14,
  reportingPct: 90.5,
  targetPct: 90,
  old90: 38,
  newestScan: '2026-12-16T06:58:00Z',
  agentsChecked: 700,
  agents: [{ version: '7.3', devices: 600 }],
  extenders: [
    { name: 'London DC', status: 'Healthy', release: '2.4.1', lastHeartbeat: '2026-12-16T06:50:00Z', disabled: false, state: 'green' },
    { name: 'Leeds DC', status: 'Running with warning', release: null, lastHeartbeat: null, disabled: false, state: 'amber' },
    { name: 'York DC', status: 'Stopped', release: null, lastHeartbeat: null, disabled: false, state: 'red' },
    { name: 'Hull DC', status: 'Running', release: null, lastHeartbeat: null, disabled: false },
  ],
  latestExtender: '2.5.0',
  connectors: [
    {
      name: 'Microsoft 365',
      type: 'Microsoft365',
      kind: 'SaaS / cloud',
      settings: 'Verified',
      sync: 'Succeeded',
      lastSync: null,
      message: null,
    },
  ],
  problems: [],
};
const connection = { name: 'Contoso Snow Atlas', enabled: true, lastTestedAt: null, lastTestStatus: 'Succeeded' };

describe('SnowAtlasCard', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const render = (data: SnowAtlasSummary | null) => act(() => root.render(<SnowAtlasCard data={data} />));

  it('shows the stored figures as they are', () => {
    render({ status: 'ok', connection, reading });
    const text = container.textContent!;
    expect(text).toContain('Active devices1,000');
    expect(text).toContain('Reporting (last 14 days)905');
    expect(text).toContain('90.5% of active devices (target 90%)');
    expect(text).toContain('Not seen for 90+ days38');
    expect(container.querySelector('[data-testid="atlas-connectors"]')!.textContent).toContain('Microsoft 365 Succeeded');
    expect(container.querySelector('[data-testid="atlas-agents"]')!.textContent).toContain('7.3: 600 devices');
    expect(text).toContain('Read from Contoso Snow Atlas on 16 Dec 2026');
    // No score here: ORBIT works that out
    expect(container.querySelector('.orbit-score')).toBeNull();
  });

  // Issue #422: each host by name, coloured by the connector's state, with the words too (not colour alone)
  it('shows each Extender coloured by its state, with words', () => {
    render({ status: 'ok', connection, reading });
    const badges = [...container.querySelectorAll('[data-testid="atlas-extenders"] .badge')];
    expect(badges.map((b) => [b.className, b.textContent])).toEqual([
      ['badge badge-green', 'London DC: Running'],
      ['badge badge-amber', 'Leeds DC: Running with errors'],
      ['badge badge-red', 'York DC: Not running'],
      ['badge badge-gray', 'Hull DC: Health not known yet'],
    ]);
    // The old count worked out on the page is gone
    expect(container.textContent).not.toContain('not reporting as healthy');
  });

  it('shows a dash for figures Snow Atlas did not return, and names failed parts', () => {
    render({
      status: 'ok',
      connection,
      reading: { ...reading, total: null, reporting: null, reportingPct: null, agents: [], problems: ['inventory', 'agents'] },
    });
    expect(container.textContent).toContain('Active devices–');
    expect(container.textContent).toContain("Snow Atlas didn't return agent versions.");
    expect(container.textContent).toContain('Parts of the last read failed: inventory, agents.');
  });

  it('says how complete the agent versions are', () => {
    const agentsNote = 'Agent versions come from a sample of 100 of 1,000 active devices.';
    render({ status: 'ok', connection, reading: { ...reading, agentsNote } });
    expect(container.textContent).toContain('7.3: 600 devices' + agentsNote);
    render({ status: 'ok', connection, reading: { ...reading, agents: [], agentsNote: 'Agent versions unknown.' } });
    expect(container.textContent).toContain('Agent versions unknown.');
  });

  it('explains each state with no reading', () => {
    render(null);
    expect(container.textContent).toContain('Reading Snow Atlas figures');
    render({ status: 'no-connection', connection: null, reading: null });
    expect(container.textContent).toContain('no Snow Atlas connection');
    render({ status: 'no-reading', connection, reading: null });
    expect(container.textContent).toContain("Contoso Snow Atlas hasn't been read yet");
    render({ status: 'unavailable', connection: null, reading: null });
    expect(container.textContent).toContain("can't be read here right now");
  });

  // Issue #548: each publisher's position with its trend in words, not only a line
  it('shows the licence position per publisher with the change in words', () => {
    render({
      status: 'ok',
      connection,
      reading,
      licencePositions: [
        {
          publisher: 'Contoso Software',
          points: [
            { date: '2026-10-01', owned: 500, required: 480, shortfall: 0 },
            { date: '2026-12-16', owned: 500, required: 530, shortfall: 30 },
          ],
        },
        { publisher: '<b>Fabrikam</b>', points: [{ date: '2026-12-16', owned: 40, required: null, shortfall: null }] },
      ],
    });
    const rows = [...container.querySelectorAll('[data-testid="atlas-licences"] tbody tr')].map((r) => r.textContent);
    expect(rows[0]).toBe('Contoso Software50053030 Shortfall up 30 since 1 Oct 2026');
    expect(rows[1]).toBe('<b>Fabrikam</b>40–– No compliance figures');
    expect(container.querySelector('[data-testid="atlas-licences"] .badge-amber')!.textContent).toBe('30');
    expect(container.querySelector('b')).toBeNull();
    render({ status: 'ok', connection, reading, licencePositions: [] });
    expect(container.querySelector('[data-testid="atlas-licences"]')).toBeNull();
  });

  it('never turns text from Snow Atlas into markup', () => {
    render({
      status: 'ok',
      connection,
      reading: { ...reading, connectors: [{ ...reading.connectors[0], message: '<img src=x onerror=alert(1)>' }] },
    });
    expect(container.querySelector('img')).toBeNull();
    expect(container.textContent).toContain('<img src=x onerror=alert(1)>');
  });
});

describe('atlasTime', () => {
  it('formats times in UTC and ignores anything else', () => {
    expect(atlasTime('2026-12-16T07:05:00Z')).toBe('16 Dec 2026, 07:05');
    expect(atlasTime('nope')).toBeNull();
    expect(atlasTime(null)).toBeNull();
  });
});
