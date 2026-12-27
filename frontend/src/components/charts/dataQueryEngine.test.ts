import { describe, expect, it } from 'vitest';
import type { Account, AccountRenewal, EstateHealthResponse, MasterServer, SupportCase } from '../../types';
import {
  buildEstateTopology,
  type DataBundle,
  parsePageLayout,
  runVisualQuery,
} from './dataQueryEngine';
import type { CrossFilterState } from './chartTypes';

const accounts = [
  { id: 'a1', name: 'Alpha', platform: 'Snow Atlas', isManagedService: true, isHotCustomer: true, deviceCount: 500 },
  { id: 'a2', name: 'Beta', platform: 'SLM', isManagedService: false, isHotCustomer: false, deviceCount: 200 },
  { id: 'a3', name: 'Gamma', platform: 'Snow Atlas', isManagedService: true, isHotCustomer: false, deviceCount: 300 },
  { id: 'a4', name: 'Retired Co', platform: 'SLM', isRetired: true, deviceCount: 999 },
] as Account[];

const cases = [
  { id: 'c1', accountId: 'a1', priority: '1 - Critical', state: 'Open' },
  { id: 'c2', accountId: 'a1', priority: '2 - High', state: 'Open' },
  { id: 'c3', accountId: 'a2', priority: '1 - Critical', state: 'Closed' },
  { id: 'c4', accountId: 'a3', priority: '2 - High', state: 'Resolved' },
] as unknown as SupportCase[];

const renewals = [
  { id: 'r1', accountId: 'a1', licenseCount: 100, endDate: '2099-01-01', expired: false },
  { id: 'r2', accountId: 'a2', licenseCount: 250, endDate: '2020-01-01', expired: true },
] as AccountRenewal[];

const servers = [
  { id: 's1', serverName: 'SC-SPE2-01', hostingType: 'SPE', speEnvironment: '2', monitorRag: 'Red', services: [], impactedAccounts: [{ id: 'a2', name: 'Beta' }], activeIssues: ['Service stopped'] },
  { id: 's2', serverName: 'SC-DED-01', hostingType: 'Dedicated', accountId: 'a1', accountName: 'Alpha', monitorRag: 'Green', services: [], impactedAccounts: [{ id: 'a1', name: 'Alpha' }], activeIssues: [] },
] as unknown as MasterServer[];

const estate = {
  generatedAt: '2026-12-27T00:00:00Z',
  servers,
  speEnvironments: [],
  snowAtlasTenants: [
    {
      accountId: 'a1',
      accountName: 'Alpha',
      platformLocation: 'UK South',
      isHotCustomer: true,
      samSupportOwner: '',
      samSupportOwnerUserId: '',
      status: 'ok',
      activeDevices: 450,
      reportingDevices: 430,
      unseen90Days: 10,
      orbitRag: 'Green',
      extenders: [],
      connectorCount: 0,
      failingConnectorCount: 0,
      connectorAlerts: [],
      readProblems: [],
    },
  ],
  snowSlmTenants: [
    {
      accountId: 'a2',
      accountName: 'Beta',
      platform: 'SLM',
      platformLocation: 'SPE 2',
      isHotCustomer: false,
      samSupportOwner: '',
      samSupportOwnerUserId: '',
      status: 'ok',
      activeDevices: 200,
      reportingDevices: 180,
      unseen90Days: 15,
      orbitRag: 'Amber',
    },
  ],
} as unknown as EstateHealthResponse;

const bundle: DataBundle = {
  accounts,
  cases,
  renewals,
  projects: [],
  tasks: [],
  servers,
  estate,
};

describe('dataQueryEngine', () => {
  it('aggregates count, sum, avg and excludes retired accounts', () => {
    const byPlatform = runVisualQuery(
      { id: 'w1', title: 'By Platform', visualType: 'bar', dataset: 'accounts', groupBy: 'platform', aggregation: 'count' , span: 6 },
      bundle
    );
    expect(byPlatform.totalRows).toBe(3);
    expect(byPlatform.points.find((p) => p.label === 'Snow Atlas')?.value).toBe(2);
    expect(byPlatform.points.find((p) => p.label === 'SLM')?.value).toBe(1);

    const sumDevices = runVisualQuery(
      { id: 'w2', title: 'Devices Sum', visualType: 'bar', dataset: 'accounts', groupBy: 'platform', valueField: 'deviceCount', aggregation: 'sum', span: 6 },
      bundle
    );
    expect(sumDevices.points.find((p) => p.label === 'Snow Atlas')?.value).toBe(800);

    const avgDevices = runVisualQuery(
      { id: 'w3', title: 'Devices Avg', visualType: 'kpi', dataset: 'accounts', valueField: 'deviceCount', aggregation: 'avg', span: 4 },
      bundle
    );
    expect(Math.round(avgDevices.scalarValue)).toBe(333);
  });

  it('supports stacked seriesBy, widget filters, global slicers and cross-filters', () => {
    const stacked = runVisualQuery(
      { id: 'w4', title: 'Cases Stacked', visualType: 'stacked-bar', dataset: 'cases', groupBy: 'priority', seriesBy: 'statusBucket', aggregation: 'count', span: 6 },
      bundle
    );
    expect(stacked.seriesKeys).toEqual(expect.arrayContaining(['Open', 'Closed']));
    const crit = stacked.points.find((p) => p.label === '1 - Critical');
    expect(crit?.series?.Open).toBe(1);
    expect(crit?.series?.Closed).toBe(1);

    const filtered = runVisualQuery(
      {
        id: 'w5',
        title: 'Open Only',
        visualType: 'kpi',
        dataset: 'cases',
        aggregation: 'count',
        filters: [{ field: 'statusBucket', op: 'eq', value: 'Open' }],
        span: 4,
      },
      bundle
    );
    expect(filtered.scalarValue).toBe(2);

    const sliced = runVisualQuery(
      { id: 'w6', title: 'Managed Atlas', visualType: 'kpi', dataset: 'accounts', aggregation: 'count', span: 4 },
      bundle,
      { platform: 'Snow Atlas', managed: 'yes', hotOnly: true }
    );
    expect(sliced.scalarValue).toBe(1);

    const neqContains = runVisualQuery(
      {
        id: 'w7',
        title: 'Filter ops',
        visualType: 'kpi',
        dataset: 'accounts',
        aggregation: 'count',
        filters: [
          { field: 'platform', op: 'neq', value: 'SLM' },
          { field: 'platform', op: 'contains', value: 'atlas' },
        ],
        span: 4,
      },
      bundle
    );
    expect(neqContains.scalarValue).toBe(2);

    const cf: CrossFilterState = {
      dataset: 'accounts',
      field: 'platform',
      value: 'Snow Atlas',
      label: 'Platform: Snow Atlas',
      accountIds: new Set(['a1', 'a3']),
    };
    const crossFiltered = runVisualQuery(
      { id: 'w8', title: 'Cases for Atlas', visualType: 'kpi', dataset: 'cases', aggregation: 'count', span: 4 },
      bundle,
      undefined,
      cf
    );
    expect(crossFiltered.scalarValue).toBe(3);
  });

  it('parses valid layout JSON and returns null for malformed input', () => {
    expect(parsePageLayout(null)).toBeNull();
    expect(parsePageLayout('{bad json')).toBeNull();
    const parsed = parsePageLayout(
      JSON.stringify({
        version: 1,
        columns: 2,
        density: 'compact',
        hiddenSections: ['visuals'],
        widgets: [{ id: 'w1', title: 'Chart', visualType: 'bar', dataset: 'accounts', aggregation: 'count', span: 6 }],
      })
    );
    expect(parsed?.columns).toBe(2);
    expect(parsed?.density).toBe('compact');
    expect(parsed?.hiddenSections).toEqual(['visuals']);
    expect(parsed?.widgets).toHaveLength(1);
  });

  it('builds estate topology covering Cloud, SLM summary, SPE 2-5 and Dedicated', () => {
    const safeBundle: DataBundle = {
      ...bundle,
      servers: bundle.servers.map((s) => ({ ...s, services: s.services ?? [] })),
    };
    const topo = buildEstateTopology(safeBundle);
    expect(topo.cloud.detail).toContain('1');
    expect(topo.slmSummary.label).toContain('SLM');
    const spe2 = topo.spe.find((n) => n.label === 'SPE 2');
    expect(spe2?.rag).toBe('Red');
    expect(topo.dedicated.rag).toBe('Green');
  });
});
