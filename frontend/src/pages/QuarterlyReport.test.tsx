import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { QuarterlyData } from './QuarterlyReport';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const section = (id: string, group: string, title: string) => ({
  id,
  group,
  title,
  figures: [{ label: `${title} figure`, value: '2', records: [{ id: 'a1', label: 'Contoso', to: '/accounts/a1' }] }],
  chart: { title: `${title} chart`, series: ['Joined', 'Left'], rows: [{ label: 'Q1 FY27', values: [1, 0] }] },
  tables: [{ name: `${title} table`, columns: [{ label: 'Customer', type: 'text' as const }, { label: 'Count', type: 'number' as const }],
    rows: [[{ v: 'Contoso', to: '/accounts/a1' }, { v: 1, records: [{ id: 'p1', label: 'A project', to: '/consultancy/p1' }] }]] }],
  notes: ['A note.'],
});
const data: QuarterlyData = {
  quarter: 'FY27Q2',
  label: 'Q2 FY27, Nov 2026 to Jan 2027',
  partial: true,
  days: 62,
  totalDays: 92,
  quarters: [{ key: 'FY27Q2', label: 'Q2 FY27, Nov 2026 to Jan 2027' }],
  headlines: [{ id: 'left', label: 'Left', value: '3', change: 'Up 2 on Q1 FY27', direction: 'up', verdict: 'worse',
    trend: [{ quarter: 'Q1 FY27', value: 1 }, { quarter: 'Q2 FY27', value: 3 }], records: [{ id: 'a1', label: 'Contoso, 1 Dec 2026', to: '/accounts/a1' }] }],
  insights: [{ text: '3 customers left, up from 1.', section: 'joining' }],
  sections: [section('joining', 'Customers', 'Joining and leaving'), section('workload', 'Teams', 'Workload')],
};
const api = vi.fn<(endpoint: string, role: string, options?: { method?: string; body?: unknown }) => Promise<unknown>>(async (endpoint) =>
  endpoint.endsWith('/sections') ? { sections: ['joining'], short: false } : data
);
vi.mock('../api/client', () => ({ apiJson: api, getBlob: vi.fn() }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'CJT', can: () => true }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

const { QuarterlyReport } = await import('./QuarterlyReport');

let host: HTMLDivElement;
let root: Root;
beforeEach(async () => {
  api.mockClear();
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
  await act(async () => root.render(<MemoryRouter initialEntries={['/reporting?tab=quarterly']}><QuarterlyReport /></MemoryRouter>));
});
afterEach(() => {
  act(() => root.unmount());
  host.remove();
  localStorage.clear();
});

const button = (name: string) =>
  [...host.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent?.trim()) === name)!;
const click = async (el: Element) => act(async () => (el as HTMLElement).click());
const accessible = async () => {
  const result = await axe.run(host, { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } });
  expect(result.violations.map((v) => v.id)).toEqual([]);
};

describe('the quarterly report', () => {
  it('shows the headline in words, what is worth knowing and only the chosen sections', async () => {
    expect(host.textContent).toContain('So far, 62 of 92 days');
    expect(host.textContent).toContain('Up 2 on Q1 FY27 (worse)');
    expect(host.textContent).toContain('3 customers left, up from 1.');
    expect(host.querySelector('article[aria-label="Joining and leaving"]')).not.toBeNull();
    expect(host.querySelector('article[aria-label="Workload"]')).toBeNull();
    await accessible();
  });

  it('opens the records behind a number', async () => {
    await click(button('Left: 3, show the records'));
    expect(document.querySelector('[role="dialog"]')?.textContent).toContain('Contoso, 1 Dec 2026');
  });

  it('opens a section in full with its table, and comes back', async () => {
    await click(button('See the detail: Joining and leaving'));
    expect(host.querySelector('[role="region"][aria-label="Joining and leaving table table"]')?.getAttribute('tabindex')).toBe('0');
    expect(button('Export CSV: Joining and leaving table')).toBeDefined();
    await accessible();
    await click(button('Back to the quarterly report'));
    expect(host.textContent).toContain('Worth knowing');
  });

  it('saves the choice of sections', async () => {
    await click(button('Choose sections'));
    const boxes = [...document.querySelectorAll<HTMLInputElement>('[role="dialog"] input')];
    await click(boxes[0]); // short view
    expect(api).toHaveBeenLastCalledWith('/reports/quarterly/sections', 'CJT', { method: 'PUT', body: { sections: ['joining'], short: true } });
    expect(host.querySelector('article')).toBeNull();
    await click(button('Show all'));
    expect(host.querySelectorAll('article')).toHaveLength(2);
  });
});
