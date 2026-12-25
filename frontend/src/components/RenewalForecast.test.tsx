import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { RenewalForecastSummary } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const forecast: RenewalForecastSummary = {
  months: 12, count: 2, withoutValue: 1, value: 10000, weighted: 7500, atRisk: 2500, best: 10000, worst: 0,
  rows: [
    { renewalId: 'r1', accountId: 'a1', accountName: 'Contoso', endDate: '2027-06-30', decideBy: '2027-03-31', daysToDecide: 80, value: 10000, band: 'amber', basis: 'band', weight: 0.75, weighted: 7500, atRisk: 2500 },
    { renewalId: 'r2', accountId: 'a2', accountName: 'Fabrikam', endDate: '2027-07-31', decideBy: '2027-07-31', daysToDecide: 202, value: null, band: 'unknown', basis: 'band', weight: 0.75, weighted: 0, atRisk: 0 },
  ],
};
let finance = true;
const fetched = vi.fn<(path: string) => Promise<{ data: RenewalForecastSummary; fromApi: boolean }>>(async () => ({ data: forecast, fromApi: true }));
vi.mock('../api/client', () => ({ fetchWithFallback: (path: string) => fetched(path) }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead', can: () => finance }) }));
const data = { renewals: [] };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));

const { RenewalForecastCard } = await import('./RenewalForecast');

let container: HTMLDivElement;
let root: Root;
beforeEach(() => {
  finance = true;
  fetched.mockClear();
  container = document.createElement('div');
  document.body.appendChild(container);
  root = createRoot(container);
});
afterEach(() => {
  act(() => root.unmount());
  container.remove();
});
const show = () => act(async () => root.render(<MemoryRouter><RenewalForecastCard /></MemoryRouter>));

it('shows the weighted forecast, best and worst case, and each renewal with its ORBIT band', async () => {
  await show();
  const text = container.textContent!;
  expect(fetched).toHaveBeenCalledWith('/renewals/forecast');
  expect(text).toContain('Renewal forecast: next 12 months');
  expect(text).toContain('£7,500');
  expect(text).toContain('£2,500');
  expect(text).toContain('1 with no value recorded');
  expect(text).toContain('Not recorded');
  expect(container.querySelector('a[href="/accounts/a1?tab=renewals"]')).not.toBeNull();
  expect(text).toContain('75%');
});

it('shows nothing and asks for nothing without finance access', async () => {
  finance = false;
  await show();
  expect(container.textContent).toBe('');
  expect(fetched).not.toHaveBeenCalled();
});
