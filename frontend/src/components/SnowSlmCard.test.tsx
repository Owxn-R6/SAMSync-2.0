import { act } from 'react';
import { createRoot, Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SnowSlmCard } from './SnowSlmCard';
import { SnowSlmSummary } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

// The no-connection message asks who is signed in (AdminConsoleLink.test.tsx covers the link)
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant' }) }));

describe('SnowSlmCard', () => {
  let host: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    host = document.createElement('div');
    document.body.appendChild(host);
    root = createRoot(host);
  });

  afterEach(() => {
    act(() => root.unmount());
    host.remove();
  });

  const render = (data: SnowSlmSummary | null) => act(() => root.render(<SnowSlmCard data={data} />));

  it('shows counts, quarantined devices, agent versions, and partial read note', () => {
    render({
      status: 'ok',
      connection: { name: 'Demo SLM', enabled: true, lastTestedAt: null, lastTestStatus: 'Succeeded' },
      reading: {
        checkedAt: '2026-12-26T09:00:00Z',
        customerId: '1',
        customerName: 'Demo Customer',
        total: 500,
        inactive: 10,
        quarantined: 4,
        reporting: 425,
        reportingDays: 7,
        reportingPct: 85,
        targetPct: 70,
        old90: 12,
        newestScan: '2026-12-26T08:45:00Z',
        usersCount: 1200,
        applicationsCount: 350,
        licencesCount: 90,
        agentsChecked: 490,
        agentsSampled: false,
        agents: [{ version: '7.3', devices: 450 }],
        agentsNote: null,
        problems: ['users'],
      },
    });

    const text = host.textContent ?? '';
    expect(text).toContain('Demo SLM');
    expect(text).toContain('CID 1');
    expect(text).toContain('500');
    expect(text).toContain('85% of active devices (target 70%)');
    expect(text).toContain('1,200');
    expect(text).toContain('7.3');
    expect(text).toContain('Parts not read on the last run: users.');
  });

  it('renders no-connection and no-reading states cleanly', () => {
    render({ status: 'no-connection', connection: null, reading: null });
    expect(host.textContent).toContain('no Snow License Manager connection');

    render({
      status: 'no-reading',
      connection: { name: 'SPE UK', enabled: true, lastTestedAt: null, lastTestStatus: null },
      reading: null,
    });
    expect(host.textContent).toContain("SPE UK hasn't been read yet");
  });
});
