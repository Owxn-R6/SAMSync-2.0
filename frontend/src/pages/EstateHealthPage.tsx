import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import {
  Activity,
  AlertTriangle,
  Cloud,
  Database,
  Download,
  Flame,
  Plus,
  RefreshCw,
  Server,
} from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { Combobox } from '../components/Combobox';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { isMyAccount, useMe } from '../data/mine';
import { extenderHealth } from '../components/snowAtlas';
import type { EstateHealthResponse, MasterServer } from '../types';
import {
  buildFallbackEstateHealth,
  describeServerIssues,
  downloadAgentConfig,
  formatCheckInAge,
  isServerAlerting,
  ragBadgeClass,
  worstServerStatus,
} from '../utils/serverHealth';
import { ServerDrawer } from './documentDetail/ServerDrawer';
import { RecordsButton } from '../components/DrillThrough';
import { goToList, showThem } from '../utils/drill';
import { useOptionalPageOverride } from '../context/PageContentContext';
import { DashboardWidgetGrid } from '../components/charts/DashboardWidgetGrid';
import { parsePageLayout } from '../components/charts/dataQueryEngine';
import type { VisualWidgetConfig } from '../components/charts/chartTypes';

type ViewTab = 'all' | 'servers' | 'slm' | 'atlas';
type HostingFilter = 'all' | 'SPE' | 'Dedicated';

const ESTATE_DEFAULT_VISUALS: VisualWidgetConfig[] = [
  {
    id: 'estate-topology',
    title: 'Estate Architecture Topology',
    subtitle: 'Cloud Snow Atlas, shared SPE (2–5), Snow SLM API & Dedicated stacks',
    visualType: 'topology',
    dataset: 'estate',
    aggregation: 'count',
    span: 12,
    palette: 'rag',
  },
  {
    id: 'estate-server-rag',
    title: 'Hosted Server Health RAG',
    subtitle: 'Dedicated & SPE servers',
    visualType: 'donut',
    dataset: 'servers',
    groupBy: 'monitorRag',
    aggregation: 'count',
    span: 4,
    palette: 'rag',
    showLegend: true,
  },
  {
    id: 'estate-platform-devices',
    title: 'Active Devices by Platform Group',
    subtitle: 'Snow Atlas vs SLM Dedicated & SPE',
    visualType: 'horizontal-bar',
    dataset: 'estate',
    groupBy: 'platformGroup',
    valueField: 'activeDevices',
    aggregation: 'sum',
    span: 8,
    palette: 'cool',
  },
];

function newEstateServer(): MasterServer {
  return {
    id: '',
    serverName: '',
    accountId: '',
    accountName: '',
    owner: 'Softcat Owned',
    purpose: 'SLM',
    hostingType: 'Dedicated',
    speEnvironment: null,
    linkedAccountIds: [],
    impactedAccounts: [],
    activeIssues: [],
    applicationVersion: '',
    operatingSystem: '',
    cpuSpec: '',
    ramGb: 0,
    diskStorageSummary: '',
    backupMethod: 'Druva',
    backupFrequency: '',
    backupRetentionPeriod: '',
    hardwareSpecStatus: 'Green',
    hardwareSpecComment: '',
    applicationVersionStatus: 'Green',
    applicationVersionComment: '',
    cpuUsagePercent: 0,
    ramUsageGb: 0,
    drives: [],
    services: [],
    automations: [],
  };
}

export const EstateHealthPage: React.FC = () => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const me = useMe();
  const {
    accounts = [],
    servers = [],
    addServer,
    updateServer,
    deleteServer,
    loadServers,
  } = useSamSyncData();
  const [searchParams, setSearchParams] = useSearchParams();

  const canWriteServers = can('documents:write');
  const [viewTab, setViewTab] = useState<ViewTab>('all');
  const [hostingFilter, setHostingFilter] = useState<HostingFilter>('all');
  // 'ok' is only reached from a "healthy" number (#677)
  const [health, setHealth] = useState<'all' | 'issues' | 'ok'>('all');
  const [mineOnly, setMineOnly] = useState(false);
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(false);
  const [estateData, setEstateData] = useState<EstateHealthResponse | null>(null);
  const [editingServer, setEditingServer] = useState<MasterServer | null>(null);
  const [dismissedFocusId, setDismissedFocusId] = useState<string | null>(null);
  const [savingServer, setSavingServer] = useState(false);

  const fallback = useMemo(
    () => buildFallbackEstateHealth(servers, accounts),
    [servers, accounts]
  );

  const refresh = useCallback(async () => {
    setLoading(true);
    try {
      const res = await fetchWithFallback<EstateHealthResponse>(
        '/estate-health',
        role,
        fallback
      );
      setEstateData(res.data);
    } finally {
      setLoading(false);
    }
  }, [fallback, role]);

  useEffect(() => {
    let cancelled = false;
    fetchWithFallback<EstateHealthResponse>('/estate-health', role, fallback)
      .then((res) => {
        if (!cancelled) setEstateData(res.data);
      })
      .catch(() => {
        // fetchWithFallback handles fallback internally; guard against unexpected rejections
      });
    return () => {
      cancelled = true;
    };
  }, [fallback, role]);

  const data = estateData ?? fallback;
  const focusedServerId = searchParams.get('server');

  const activeEditingServer = useMemo(() => {
    if (editingServer) return editingServer;
    if (!focusedServerId || focusedServerId === dismissedFocusId) return null;
    const match = data.servers.find((s) => s.id === focusedServerId);
    return match ? { ...match } : null;
  }, [editingServer, focusedServerId, dismissedFocusId, data.servers]);

  const myAccountIds = useMemo(() => {
    return new Set(accounts.filter((a) => isMyAccount(me, a)).map((a) => a.id));
  }, [accounts, me]);

  const q = search.trim().toLowerCase();

  const filteredServers = useMemo(() => {
    return data.servers.filter((s) => {
      if (hostingFilter !== 'all' && (s.hostingType ?? 'Dedicated') !== hostingFilter) return false;
      if (health !== 'all' && isServerAlerting(s) !== (health === 'issues')) return false;
      if (mineOnly) {
        const matchesMine =
          myAccountIds.has(s.accountId) ||
          (s.impactedAccounts?.some((imp) => myAccountIds.has(imp.id)) ?? false);
        if (!matchesMine) return false;
      }
      if (q) {
        const hay = [
          s.serverName,
          s.purpose,
          s.accountName,
          s.hostingType === 'SPE' ? `spe ${s.speEnvironment ?? ''}` : 'dedicated',
          ...(s.impactedAccounts?.map((i) => i.name) ?? []),
          ...describeServerIssues(s),
        ]
          .join(' ')
          .toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [data.servers, hostingFilter, health, mineOnly, myAccountIds, q]);

  const filteredTenants = useMemo(() => {
    return data.snowAtlasTenants.filter((t) => {
      if (health !== 'all' && !!t.needsAttention !== (health === 'issues')) return false;
      if (mineOnly && !myAccountIds.has(t.accountId)) return false;
      if (q) {
        const hay = [
          t.accountName,
          t.platformLocation,
          t.samSupportOwner,
          t.connectionName ?? '',
          ...t.attentionReasons,
          ...t.extenders.map((x) => x.name),
        ]
          .join(' ')
          .toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [data.snowAtlasTenants, health, mineOnly, myAccountIds, q]);

  const serverStats = useMemo(() => {
    const alerting = data.servers.filter((s) => isServerAlerting(s));
    const healthy = data.servers.length - alerting.length;
    const impacted = new Map<string, string>();
    for (const s of alerting) {
      if (s.accountId) impacted.set(s.accountId, s.accountName || impacted.get(s.accountId) || s.accountId);
      for (const imp of s.impactedAccounts ?? []) impacted.set(imp.id, imp.name);
    }
    return {
      total: data.servers.length,
      healthy,
      alerting: alerting.length,
      impactedCustomers: impacted.size,
      impacted: [...impacted].map(([id, label]) => ({ id, label, to: `/accounts/${encodeURIComponent(id)}` })),
    };
  }, [data.servers]);

  const atlasStats = useMemo(() => {
    const total = data.snowAtlasTenants.length;
    const attention = data.snowAtlasTenants.filter((t) => t.needsAttention).length;
    const activeDevices = data.snowAtlasTenants.reduce((sum, t) => sum + (t.activeDevices ?? 0), 0);
    const reportingDevices = data.snowAtlasTenants.reduce((sum, t) => sum + (t.reportingDevices ?? 0), 0);
    return { total, healthy: total - attention, attention, activeDevices, reportingDevices };
  }, [data.snowAtlasTenants]);

  const slmTenants = useMemo(() => data.snowSlmTenants ?? [], [data.snowSlmTenants]);

  const filteredSlmTenants = useMemo(() => {
    return slmTenants.filter((t) => {
      const hosting = t.isSpeShared ? 'SPE' : 'Dedicated';
      if (hostingFilter !== 'all' && hosting !== hostingFilter) return false;
      if (health !== 'all' && !!t.needsAttention !== (health === 'issues')) return false;
      if (mineOnly && !myAccountIds.has(t.accountId)) return false;
      if (q) {
        const hay = [
          t.accountName,
          t.platform,
          t.platformLocation,
          t.isSpeShared ? `spe ${t.speEnvironment ?? ''}` : 'dedicated',
          t.samSupportOwner,
          t.connectionName ?? '',
          ...t.attentionReasons,
        ]
          .join(' ')
          .toLowerCase();
        if (!hay.includes(q)) return false;
      }
      return true;
    });
  }, [slmTenants, hostingFilter, health, mineOnly, myAccountIds, q]);

  const slmStats = useMemo(() => {
    const total = slmTenants.length;
    const attention = slmTenants.filter((t) => t.needsAttention).length;
    const activeDevices = slmTenants.reduce((sum, t) => sum + (t.activeDevices ?? 0), 0);
    const reportingDevices = slmTenants.reduce((sum, t) => sum + (t.reportingDevices ?? 0), 0);
    return { total, healthy: total - attention, attention, activeDevices, reportingDevices };
  }, [slmTenants]);

  // A number shows just what it counted: its tab, with every other filter cleared
  const show = (view: ViewTab, only: 'all' | 'issues' | 'ok' = 'all', hosting: HostingFilter = 'all') => {
    setViewTab(view);
    setHealth(only);
    setHostingFilter(hosting);
    setMineOnly(false);
    setSearch('');
    goToList(`estate-${view}`);
  };
  const countButton = (n: number, what: string, className: string, text: React.ReactNode, onClick: () => void) =>
    n === 0 ? (
      <span className={className}>{text}</span>
    ) : (
      <button type="button" className={className} aria-label={text === n ? showThem(n, what) : `${text} — ${showThem(n, what)}`} onClick={onClick}>
        {text}
      </button>
    );

  const closeDrawer = () => {
    setEditingServer(null);
    if (focusedServerId) {
      setDismissedFocusId(focusedServerId);
    }
    if (searchParams.has('server')) {
      const next = new URLSearchParams(searchParams);
      next.delete('server');
      setSearchParams(next, { replace: true });
    }
  };

  const handleSaveServer = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!activeEditingServer || savingServer) return;
    setSavingServer(true);
    try {
      const saved = activeEditingServer.id
        ? await updateServer(activeEditingServer)
        : await addServer(activeEditingServer);
      showToast(`Saved server "${saved.serverName}"`);
      closeDrawer();
      await loadServers();
      await refresh();
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Failed to save server.', 'error');
    } finally {
      setSavingServer(false);
    }
  };

  const handleDeleteServer = async () => {
    if (!activeEditingServer) return;
    await deleteServer(activeEditingServer.id);
    showToast(`Deleted server "${activeEditingServer.serverName}"`);
    closeDrawer();
    await loadServers();
    await refresh();
  };

  const estateOverride = useOptionalPageOverride('/estate-health');
  const estateLayout = useMemo(() => parsePageLayout(estateOverride?.layoutJson), [estateOverride?.layoutJson]);
  const showEstateVisuals = !(estateLayout?.hiddenSections ?? []).includes('visuals');
  const estateBundle = useMemo(
    () => ({
      accounts,
      cases: [],
      renewals: [],
      projects: [],
      tasks: [],
      servers: data.servers,
      estate: data,
    }),
    [accounts, data]
  );

  return (
    <div>
      <div className="page-header">
        <div>
          <h1 style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <Activity size={22} aria-hidden="true" /> Estate Health
          </h1>
          <p className="page-subtitle">
            Unified operational view of hosted Dedicated &amp; shared SPE servers, Snow License Manager (SLM) customers,
            and Snow Atlas cloud tenants. ORBIT scores and extender states are shown as saved.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn" disabled={loading} onClick={() => void refresh()}>
            <RefreshCw size={14} aria-hidden="true" /> {loading ? 'Refreshing…' : 'Refresh'}
          </button>
          {canWriteServers && (
            <button
              type="button"
              className="btn btn-primary"
              onClick={() => setEditingServer(newEstateServer())}
            >
              <Plus size={14} aria-hidden="true" /> Add Server
            </button>
          )}
        </div>
      </div>

      {/* KPI Summary Strip */}
      <div className="kpi-grid" style={{ marginBottom: 16 }}>
        <div className="kpi-card">
          <div className="kpi-label">Hosted Servers</div>
          <div className="kpi-value">
            {countButton(serverStats.total, 'hosted servers', 'count-link', serverStats.total, () => show('servers'))}
          </div>
          <div className="kpi-meta">
            {countButton(serverStats.healthy, 'healthy servers', 'badge badge-green', `${serverStats.healthy} healthy`, () => show('servers', 'ok'))}{' '}
            {serverStats.alerting > 0 && (
              countButton(serverStats.alerting, 'alerting servers', 'badge badge-red', `${serverStats.alerting} alerting`, () => show('servers', 'issues'))
            )}
          </div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Customers Affected by Alerts</div>
          <div className="kpi-value">
            <RecordsButton what="customers affected by alerts" count={serverStats.impactedCustomers} records={() => serverStats.impacted} />
          </div>
          <div className="kpi-meta">Across Dedicated and shared SPE environments</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Shared SPE Environments</div>
          <div className="kpi-value">
            {countButton(data.speEnvironments.length, 'shared SPE environments', 'count-link', data.speEnvironments.length, () => show('servers', 'all', 'SPE'))}
          </div>
          <div className="kpi-meta" style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
            {data.speEnvironments.length === 0 ? (
              <span>None configured</span>
            ) : (
              data.speEnvironments.map((env) => (
                <span key={env.speEnvironment} className={`badge ${ragBadgeClass(env.worstRag)}`}>
                  SPE {env.speEnvironment}: {env.worstRag}
                </span>
              ))
            )}
          </div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Snow SLM Customers</div>
          <div className="kpi-value">
            {countButton(slmStats.total, 'Snow SLM customers', 'count-link', slmStats.total, () => show('slm'))}
          </div>
          <div className="kpi-meta">
            {countButton(slmStats.healthy, 'healthy Snow SLM customers', 'badge badge-green', `${slmStats.healthy} ok`, () => show('slm', 'ok'))}{' '}
            {slmStats.attention > 0 && (
              countButton(slmStats.attention, 'Snow SLM customers needing attention', 'badge badge-amber', `${slmStats.attention} attention`, () => show('slm', 'issues'))
            )}{' '}
            {slmStats.activeDevices > 0 && (
              <span>
                ({slmStats.reportingDevices.toLocaleString('en-GB')} /{' '}
                {slmStats.activeDevices.toLocaleString('en-GB')} reporting)
              </span>
            )}
          </div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Snow Atlas Cloud Tenants</div>
          <div className="kpi-value">
            {countButton(atlasStats.total, 'Snow Atlas tenants', 'count-link', atlasStats.total, () => show('atlas'))}
          </div>
          <div className="kpi-meta">
            {countButton(atlasStats.healthy, 'healthy Snow Atlas tenants', 'badge badge-green', `${atlasStats.healthy} ok`, () => show('atlas', 'ok'))}{' '}
            {atlasStats.attention > 0 && (
              countButton(atlasStats.attention, 'Snow Atlas tenants needing attention', 'badge badge-amber', `${atlasStats.attention} attention`, () => show('atlas', 'issues'))
            )}{' '}
            {atlasStats.activeDevices > 0 && (
              <span>
                ({atlasStats.reportingDevices.toLocaleString('en-GB')} /{' '}
                {atlasStats.activeDevices.toLocaleString('en-GB')} reporting)
              </span>
            )}
          </div>
        </div>
      </div>

      {/* Visual Estate Summary Diagrams */}
      {showEstateVisuals && viewTab === 'all' && (
        <div style={{ marginBottom: 16 }}>
          <DashboardWidgetGrid
            title="Estate diagrams"
            widgets={ESTATE_DEFAULT_VISUALS}
            bundle={estateBundle}
            compact={estateLayout?.density === 'compact'}
          />
        </div>
      )}

      {/* Filters & View Switch */}
      <div className="card" style={{ marginBottom: 16 }}>
        <div
          className="card-body"
          style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 10, justifyContent: 'space-between' }}
        >
          <div className="tabs" style={{ marginBottom: 0 }}>
            <button
              type="button"
              className={`tab-btn ${viewTab === 'all' ? 'active' : ''}`}
              onClick={() => setViewTab('all')}
            >
              All Estate
            </button>
            <button
              type="button"
              className={`tab-btn ${viewTab === 'servers' ? 'active' : ''}`}
              onClick={() => setViewTab('servers')}
            >
              <Server size={13} aria-hidden="true" /> Hosted Servers ({filteredServers.length})
            </button>
            <button
              type="button"
              className={`tab-btn ${viewTab === 'slm' ? 'active' : ''}`}
              onClick={() => setViewTab('slm')}
            >
              <Database size={13} aria-hidden="true" /> Snow SLM ({filteredSlmTenants.length})
            </button>
            <button
              type="button"
              className={`tab-btn ${viewTab === 'atlas' ? 'active' : ''}`}
              onClick={() => setViewTab('atlas')}
            >
              <Cloud size={13} aria-hidden="true" /> Snow Atlas Cloud ({filteredTenants.length})
            </button>
          </div>

          <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 8 }}>
            <input
              type="search"
              className="input"
              aria-label="Filter servers and Snow Atlas tenants"
              placeholder="Search servers, customers, issues..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              style={{ width: 240 }}
            />
            {viewTab !== 'atlas' && (
              <Combobox
                aria-label="Hosting type filter"
                className="select"
                style={{ width: 'auto' }}
                value={hostingFilter}
                onChange={(e) => setHostingFilter(e.target.value as HostingFilter)}
              >
                <option value="all">All Hosting</option>
                <option value="SPE">SPE Shared</option>
                <option value="Dedicated">Dedicated</option>
              </Combobox>
            )}
            <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 13 }}>
              <input
                type="checkbox"
                checked={health === 'issues'}
                onChange={(e) => setHealth(e.target.checked ? 'issues' : 'all')}
              />
              Issues only
            </label>
            {health === 'ok' && (
              <button type="button" className="btn btn-sm" onClick={() => setHealth('all')}>
                Healthy only: show all
              </button>
            )}
            <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 13 }}>
              <input
                type="checkbox"
                checked={mineOnly}
                onChange={(e) => setMineOnly(e.target.checked)}
              />
              My customers
            </label>
          </div>
        </div>
      </div>

      {/* SPE Shared Environments Grid */}
      {(viewTab === 'all' || viewTab === 'servers') && data.speEnvironments.length > 0 && hostingFilter !== 'Dedicated' && (
        <div style={{ marginBottom: 16 }}>
          <h2 style={{ fontSize: 16, marginBottom: 10 }}>Shared SPE Environments</h2>
          <div className="kpi-grid" style={{ gridTemplateColumns: 'repeat(auto-fit, minmax(240px, 1fr))' }}>
            {data.speEnvironments.map((env) => (
              <div key={env.speEnvironment} className="card" data-testid={`spe-card-${env.speEnvironment}`}>
                <div className="card-header" style={{ padding: '10px 14px' }}>
                  <strong>SPE {env.speEnvironment}</strong>
                  <span className={`badge ${ragBadgeClass(env.worstRag)}`}>{env.worstRag}</span>
                </div>
                <div className="card-body" style={{ padding: '10px 14px', display: 'grid', gap: 8 }}>
                  <div style={{ fontSize: 12.5, color: 'var(--text-secondary)' }}>
                    {env.serverCount} server{env.serverCount === 1 ? '' : 's'} · {env.customerCount} customer
                    {env.customerCount === 1 ? '' : 's'}
                    {env.activeIssueCount > 0 && ` · ${env.activeIssueCount} active alert${env.activeIssueCount === 1 ? '' : 's'}`}
                  </div>
                  {env.servers.length > 0 && (
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6 }}>
                      {env.servers.map((srvName) => {
                        const srv = data.servers.find((s) => s.serverName === srvName);
                        return (
                          <button
                            key={srvName}
                            type="button"
                            className="btn btn-sm"
                            onClick={() => srv && setEditingServer({ ...srv })}
                          >
                            {srvName}
                          </button>
                        );
                      })}
                    </div>
                  )}
                  {env.impactedAccounts.length > 0 && (
                    <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
                      {env.impactedAccounts.slice(0, 6).map((acc) => (
                        <Link
                          key={acc.id}
                          to={`/accounts/${encodeURIComponent(acc.id)}`}
                          className={`badge ${acc.isHotCustomer ? 'badge-red' : 'badge-blue'}`}
                        >
                          {acc.isHotCustomer && <Flame size={10} aria-hidden="true" />} {acc.name}
                        </Link>
                      ))}
                      {env.impactedAccounts.length > 6 && (
                        <RecordsButton
                          what={`customers on SPE ${env.speEnvironment}`}
                          count={env.impactedAccounts.length}
                          label={`+${env.impactedAccounts.length - 6} more — ${showThem(env.impactedAccounts.length, `customers on SPE ${env.speEnvironment}`)}`}
                          className="badge badge-gray"
                          records={() => env.impactedAccounts.map((a) => ({ id: a.id, label: a.name, to: `/accounts/${encodeURIComponent(a.id)}` }))}
                        >
                          +{env.impactedAccounts.length - 6} more
                        </RecordsButton>
                      )}
                    </div>
                  )}
                </div>
              </div>
            ))}
          </div>
        </div>
      )}

      {/* Hosted Servers Table */}
      {(viewTab === 'all' || viewTab === 'servers') && (
        <div id="estate-servers" tabIndex={-1} className="card" style={{ marginBottom: 16 }}>
          <div className="card-header">
            <h2>Hosted Servers ({filteredServers.length})</h2>
          </div>
          <div className="card-body">
            {filteredServers.length === 0 ? (
              <div className="empty-state">
                <Server size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                <p>No hosted servers match the current filters.</p>
              </div>
            ) : (
              <table className="data-table">
                <thead>
                  <tr>
                    <th scope="col">Server</th>
                    <th scope="col">Hosting</th>
                    <th scope="col">Customer(s)</th>
                    <th scope="col">Purpose</th>
                    <th scope="col">Monitor</th>
                    <th scope="col">Services</th>
                    <th scope="col">Folders</th>
                    <th scope="col">Database</th>
                    <th scope="col">Active Alerts</th>
                    <th scope="col">Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredServers.map((s) => {
                    const checkIn = formatCheckInAge(s.lastTelemetryAt);
                    const issues = describeServerIssues(s);
                    const rag = s.monitorRag ? worstServerStatus(s) : null;
                    const stoppedCount = s.services.filter((svc) => svc.status.toLowerCase() !== 'running').length;
                    const isSpe = s.hostingType === 'SPE';
                    return (
                      <tr key={s.id} className="clickable" onClick={() => setEditingServer({ ...s })}>
                        <td>
                          <button type="button" className="table-link" style={{ fontWeight: 600 }}>
                            {s.serverName}
                          </button>
                        </td>
                        <td>
                          {isSpe ? (
                            <span className="badge badge-blue">
                              {s.speEnvironment ? `SPE ${s.speEnvironment}` : 'SPE'}
                            </span>
                          ) : (
                            <span className="badge badge-gray">Dedicated</span>
                          )}
                        </td>
                        <td onClick={(e) => e.stopPropagation()}>
                          {isSpe && s.impactedAccounts?.length ? (
                            <span>{s.impactedAccounts.length} customer(s)</span>
                          ) : !isSpe && s.accountId ? (
                            <Link className="table-link" to={`/accounts/${encodeURIComponent(s.accountId)}`}>
                              {s.accountName || s.accountId}
                            </Link>
                          ) : (
                            <span className="badge badge-amber">No customer</span>
                          )}
                        </td>
                        <td>{s.purpose}</td>
                        <td>
                          {rag ? (
                            <div style={{ display: 'flex', flexDirection: 'column', gap: 2 }}>
                              <span>
                                <span className={`badge ${ragBadgeClass(rag)}`}>{rag}</span>
                                {checkIn.state && checkIn.state !== 'Live' && (
                                  <>
                                    {' '}
                                    <span className={`badge ${checkIn.state === 'Offline' ? 'badge-red' : 'badge-amber'}`}>
                                      {checkIn.state}
                                    </span>
                                  </>
                                )}
                              </span>
                              <span style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{checkIn.text}</span>
                            </div>
                          ) : (
                            <span className="badge badge-gray">Never reported</span>
                          )}
                        </td>
                        <td>
                          {s.services.length === 0 ? (
                            '—'
                          ) : stoppedCount > 0 ? (
                            <span className="badge badge-red">{stoppedCount} stopped</span>
                          ) : (
                            <span className="badge badge-green">{s.services.length}/{s.services.length} running</span>
                          )}
                        </td>
                        <td>
                          {s.folders && s.folders.length > 0 ? (
                            (() => {
                              const alerts = s.folders.filter((f) => f.status !== 'Green').length;
                              return alerts > 0 ? (
                                <span className="badge badge-amber">{alerts} alert</span>
                              ) : (
                                <span className="badge badge-green">{s.folders.length} ok</span>
                              );
                            })()
                          ) : (
                            '—'
                          )}
                        </td>
                        <td>
                          {s.database ? (
                            <span className={`badge ${ragBadgeClass(s.database.status)}`}>
                              {s.database.reachable ? 'Online' : 'Unreachable'}
                            </span>
                          ) : (
                            '—'
                          )}
                        </td>
                        <td>
                          {issues.length > 0 ? (
                            <div style={{ display: 'flex', alignItems: 'center', gap: 4, fontSize: 12.5 }}>
                              <AlertTriangle size={13} aria-hidden="true" />
                              <span>{issues[0]}{issues.length > 1 ? ` (+${issues.length - 1})` : ''}</span>
                            </div>
                          ) : (
                            <span className="badge badge-green">Healthy</span>
                          )}
                        </td>
                        <td onClick={(e) => e.stopPropagation()}>
                          <button
                            type="button"
                            className="btn btn-sm"
                            title={`Download agent config for ${s.serverName}`}
                            onClick={() => void downloadAgentConfig(s, role)}
                          >
                            <Download size={13} aria-hidden="true" /> Config
                          </button>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
          </div>
        </div>
      )}

      {/* Snow License Manager (SLM) Tenants Table */}
      {(viewTab === 'all' || viewTab === 'slm') && (
        <div id="estate-slm" tabIndex={-1} className="card" style={{ marginBottom: 16 }}>
          <div className="card-header">
            <h2>Snow License Manager (SLM) Tenants ({filteredSlmTenants.length})</h2>
          </div>
          <div className="card-body">
            {filteredSlmTenants.length === 0 ? (
              <div className="empty-state">
                <Database size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                <p>No Snow SLM customers match the current filters.</p>
              </div>
            ) : (
              <table className="data-table">
                <thead>
                  <tr>
                    <th scope="col">Customer</th>
                    <th scope="col">Hosting / Location</th>
                    <th scope="col">ORBIT Health</th>
                    <th scope="col">Devices / Reporting</th>
                    <th scope="col">90+ Days Unseen</th>
                    <th scope="col">Users / Apps / Licences</th>
                    <th scope="col">Last Read</th>
                    <th scope="col">Attention</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredSlmTenants.map((t) => {
                    const lastRead = formatCheckInAge(t.checkedAt);
                    const hasCounts = t.usersCount != null || t.applicationsCount != null || t.licencesCount != null;
                    return (
                      <tr key={t.accountId}>
                        <td>
                          <Link className="table-link" to={`/accounts/${encodeURIComponent(t.accountId)}`} style={{ fontWeight: 600 }}>
                            {t.accountName}
                          </Link>
                          {t.isHotCustomer && (
                            <>
                              {' '}
                              <span className="badge badge-red">
                                <Flame size={10} aria-hidden="true" /> HOT
                              </span>
                            </>
                          )}
                        </td>
                        <td>
                          {t.isSpeShared ? (
                            <span className="badge badge-blue">
                              {t.speEnvironment ? `SPE ${t.speEnvironment}` : 'SPE Shared'}
                            </span>
                          ) : (
                            <span className="badge badge-gray">
                              {t.platformLocation || 'Dedicated'}
                            </span>
                          )}
                        </td>
                        <td>
                          {t.orbitRag ? (
                            <span className={`badge ${ragBadgeClass(t.orbitRag)}`}>
                              {t.orbitScore != null ? `${t.orbitScore} · ` : ''}{t.orbitRag}
                            </span>
                          ) : (
                            <span className="badge badge-gray">Unscored</span>
                          )}
                        </td>
                        <td>
                          {t.activeDevices != null ? (
                            <>
                              {t.reportingDevices?.toLocaleString('en-GB') ?? '–'} / {t.activeDevices.toLocaleString('en-GB')}
                              {t.reportingPct != null ? ` (${t.reportingPct}%)` : ''}
                            </>
                          ) : (
                            '—'
                          )}
                        </td>
                        <td>{t.unseen90Days != null ? t.unseen90Days.toLocaleString('en-GB') : '—'}</td>
                        <td>
                          {hasCounts
                            ? `${t.usersCount?.toLocaleString('en-GB') ?? '–'} / ${t.applicationsCount?.toLocaleString('en-GB') ?? '–'} / ${t.licencesCount?.toLocaleString('en-GB') ?? '–'}`
                            : '—'}
                        </td>
                        <td>{t.checkedAt ? lastRead.text : t.status}</td>
                        <td>
                          {t.needsAttention ? (
                            <span className="badge badge-amber" title={t.attentionReasons.join('\n')}>
                              {t.attentionReasons[0]}{t.attentionReasons.length > 1 ? ` (+${t.attentionReasons.length - 1})` : ''}
                            </span>
                          ) : (
                            <span className="badge badge-green">Healthy</span>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
          </div>
        </div>
      )}

      {/* Snow Atlas Cloud Tenants Table */}
      {(viewTab === 'all' || viewTab === 'atlas') && (
        <div id="estate-atlas" tabIndex={-1} className="card">
          <div className="card-header">
            <h2>Snow Atlas Cloud Tenants ({filteredTenants.length})</h2>
          </div>
          <div className="card-body">
            {filteredTenants.length === 0 ? (
              <div className="empty-state">
                <Cloud size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
                <p>No Snow Atlas tenants match the current filters.</p>
              </div>
            ) : (
              <table className="data-table">
                <thead>
                  <tr>
                    <th scope="col">Customer</th>
                    <th scope="col">Region</th>
                    <th scope="col">ORBIT Health</th>
                    <th scope="col">Devices / Reporting</th>
                    <th scope="col">90+ Days Unseen</th>
                    <th scope="col">Extenders</th>
                    <th scope="col">Connectors</th>
                    <th scope="col">Last Read</th>
                    <th scope="col">Attention</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredTenants.map((t) => {
                    const lastRead = formatCheckInAge(t.checkedAt);
                    const badExtenders = t.extenders.filter((x) => x.state === 'red' || x.state === 'amber');
                    return (
                      <tr key={t.accountId}>
                        <td>
                          <Link className="table-link" to={`/accounts/${encodeURIComponent(t.accountId)}`} style={{ fontWeight: 600 }}>
                            {t.accountName}
                          </Link>
                          {t.isHotCustomer && (
                            <>
                              {' '}
                              <span className="badge badge-red">
                                <Flame size={10} aria-hidden="true" /> HOT
                              </span>
                            </>
                          )}
                        </td>
                        <td>{t.platformLocation || '—'}</td>
                        <td>
                          {t.orbitRag ? (
                            <span className={`badge ${ragBadgeClass(t.orbitRag)}`}>
                              {t.orbitScore != null ? `${t.orbitScore} · ` : ''}{t.orbitRag}
                            </span>
                          ) : (
                            <span className="badge badge-gray">Unscored</span>
                          )}
                        </td>
                        <td>
                          {t.activeDevices != null ? (
                            <>
                              {t.reportingDevices?.toLocaleString('en-GB') ?? '–'} / {t.activeDevices.toLocaleString('en-GB')}
                              {t.reportingPct != null ? ` (${t.reportingPct}%)` : ''}
                            </>
                          ) : (
                            '—'
                          )}
                        </td>
                        <td>{t.unseen90Days != null ? t.unseen90Days.toLocaleString('en-GB') : '—'}</td>
                        <td>
                          {t.extenders.length === 0 ? (
                            '—'
                          ) : badExtenders.length > 0 ? (
                            <div style={{ display: 'flex', flexWrap: 'wrap', gap: 4 }}>
                              {badExtenders.slice(0, 2).map((x, i) => {
                                const h = extenderHealth(x.state);
                                return (
                                  <span key={`${x.name}-${i}`} className={`badge ${h.badge}`}>
                                    {x.name}: {h.label}
                                  </span>
                                );
                              })}
                              {badExtenders.length > 2 && (
                                <span className="badge badge-gray">+{badExtenders.length - 2}</span>
                              )}
                            </div>
                          ) : (
                            <span className="badge badge-green">{t.extenders.length} ok</span>
                          )}
                        </td>
                        <td>
                          {t.connectorCount === 0 ? (
                            '—'
                          ) : t.failingConnectorCount > 0 ? (
                            <span className="badge badge-amber">{t.failingConnectorCount} alert</span>
                          ) : (
                            <span className="badge badge-green">{t.connectorCount} ok</span>
                          )}
                        </td>
                        <td>{t.checkedAt ? lastRead.text : t.status}</td>
                        <td>
                          {t.needsAttention ? (
                            <span className="badge badge-amber" title={t.attentionReasons.join('\n')}>
                              {t.attentionReasons[0]}{t.attentionReasons.length > 1 ? ` (+${t.attentionReasons.length - 1})` : ''}
                            </span>
                          ) : (
                            <span className="badge badge-green">Healthy</span>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            )}
          </div>
        </div>
      )}

      {activeEditingServer && (
        <ServerDrawer
          canEdit={canWriteServers}
          editingServer={activeEditingServer}
          setEditingServer={(srv) => (srv ? setEditingServer(srv) : closeDrawer())}
          savingServer={savingServer}
          handleSaveServer={handleSaveServer}
          accounts={accounts}
          onDelete={handleDeleteServer}
        />
      )}
    </div>
  );
};
