import React, { useEffect, useState, useCallback } from 'react';
import { Link } from 'react-router-dom';
import { ExternalLink, RefreshCw } from 'lucide-react';
import { adminApi } from '../api/adminApi';
import { useReconnectCount } from '../api/connection';
import { auditTarget } from '../utils/auditTarget';
import { DataModeCard } from '../components/DataModeCard';
import { AiSummariesCard } from '../components/AiSummariesCard';
import { HealthScoreCard } from '../components/HealthScoreCard';
import {
  AccessRequest,
  AdminUser,
  ApiClientSummary,
  AuditLogItem,
  AutomationRule,
  HealthResponse,
  PlatformConnection,
} from '../types';

interface OverviewPageProps {
  health: HealthResponse | null;
  onRefreshGlobal: () => Promise<void>;
}

export const OverviewPage: React.FC<OverviewPageProps> = ({ health, onRefreshGlobal }) => {
  const [loading, setLoading] = useState(true);
  const [usersCount, setUsersCount] = useState(0);
  const [pendingCount, setPendingCount] = useState(0);
  const [clientsCount, setClientsCount] = useState(0);
  const [rulesCount, setRulesCount] = useState(0);
  const [connectionsCount, setConnectionsCount] = useState(0);
  const [recentAudit, setRecentAudit] = useState<AuditLogItem[]>([]);

  const fetchCounts = useCallback(
    () =>
      Promise.all([
        adminApi.get<AdminUser[]>('/api/users'),
        adminApi.get<{ pendingCount: number; requests: AccessRequest[] }>('/api/users/access-requests'),
        adminApi.get<{ clients: ApiClientSummary[] }>('/api/api-clients'),
        adminApi.get<{ rules: AutomationRule[] }>('/api/automation/overview'),
        adminApi.get<{ connections: PlatformConnection[] }>('/api/connections'),
        adminApi.get<{ items: AuditLogItem[] }>('/api/audit?limit=8'),
      ])
        .then(([users, reqs, clientsRes, autoRes, connRes, auditRes]) => {
          setUsersCount(users.filter((u) => u.isActive).length);
          setPendingCount(reqs.pendingCount ?? 0);
          setClientsCount(clientsRes.clients.filter((c) => c.isActive).length);
          setRulesCount(autoRes.rules.filter((r) => r.isEnabled).length);
          setConnectionsCount(connRes.connections.filter((c) => c.isEnabled).length);
          setRecentAudit(auditRes.items);
        })
        .finally(() => setLoading(false)),
    []
  );
  const load = () => {
    setLoading(true);
    return fetchCounts();
  };

  const reconnects = useReconnectCount();
  useEffect(() => {
    void fetchCounts();
  }, [fetchCounts, reconnects]);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Overview</h1>
          <p>Central administration across SAMSync 2.0, ORBIT, and Shared Platform Engines.</p>
        </div>
        <button
          type="button"
          className="btn"
          onClick={() => {
            void onRefreshGlobal();
            void load();
          }}
        >
          <RefreshCw size={14} />
          <span>Refresh status</span>
        </button>
      </div>

      <div className="card" style={{ marginBottom: 16 }}>
        <div className="card-header" style={{ marginBottom: 8 }}>
          <h2 className="card-title">Connected Platform Services</h2>
        </div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'center' }}>
          <span className={`pill ${health?.mode === 'postgres' ? (health.databaseConnected ? 'pill-green' : 'pill-red') : 'pill-info'}`}>
            Database: {health?.mode === 'postgres' ? (health.databaseConnected ? 'PostgreSQL Connected' : 'Disconnected') : 'Local Demo Store'}
          </span>
          <span className={`pill ${health?.autoEngineConfigured ? 'pill-green' : 'pill-amber'}`}>
            Automation Engine: {health?.autoEngineConfigured ? 'Wired' : 'Direct / Demo'}
          </span>
          <span className={`pill ${health?.notifyEngineConfigured ? 'pill-green' : 'pill-muted'}`}>
            Notify Engine: {health?.notifyEngineConfigured ? 'Wired' : 'Not Configured'}
          </span>
          <span style={{ flex: 1 }} />
          {health?.samsyncSiteUrl && (
            <a href={health.samsyncSiteUrl} target="_blank" rel="noreferrer" className="btn btn-sm">
              <span>Open SAMSync</span>
              <ExternalLink size={12} />
            </a>
          )}
          {health?.orbitSiteUrl && (
            <a href={health.orbitSiteUrl} target="_blank" rel="noreferrer" className="btn btn-sm">
              <span>Open ORBIT</span>
              <ExternalLink size={12} />
            </a>
          )}
          {health?.visualWorkflowUrl && (
            <a href={health.visualWorkflowUrl} target="_blank" rel="noreferrer" className="btn btn-sm btn-primary">
              <span>Open workflow editor</span>
              <ExternalLink size={12} />
            </a>
          )}
        </div>
      </div>

      <DataModeCard />
      <AiSummariesCard />
      <HealthScoreCard />

      <div className="kpi-grid">
        <Link to="/users" className="kpi-card" style={{ textDecoration: 'none', color: 'inherit' }}>
          <div className="kpi-label">Active Staff Accounts</div>
          <div className="kpi-value">{loading ? '—' : usersCount}</div>
          <div className="kpi-sub">{pendingCount > 0 ? `${pendingCount} pending access request(s)` : 'No pending requests'}</div>
        </Link>
        <Link to="/api-clients" className="kpi-card" style={{ textDecoration: 'none', color: 'inherit' }}>
          <div className="kpi-label">Active API Credentials</div>
          <div className="kpi-value">{loading ? '—' : clientsCount}</div>
          <div className="kpi-sub">Keys that let other systems connect</div>
        </Link>
        <Link to="/automation" className="kpi-card" style={{ textDecoration: 'none', color: 'inherit' }}>
          <div className="kpi-label">Enabled Automation Rules</div>
          <div className="kpi-value">{loading ? '—' : rulesCount}</div>
          <div className="kpi-sub">Jobs that run on their own</div>
        </Link>
        <Link to="/connections" className="kpi-card" style={{ textDecoration: 'none', color: 'inherit' }}>
          <div className="kpi-label">Platform Connections</div>
          <div className="kpi-value">{loading ? '—' : connectionsCount}</div>
          <div className="kpi-sub">Links to other systems, switched on</div>
        </Link>
      </div>

      <div className="card">
        <div className="card-header">
          <h2 className="card-title">Recent Cross-App Audit Activity</h2>
          <Link to="/audit" className="btn btn-sm">View full audit log</Link>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Time</th>
                <th>App</th>
                <th>Actor</th>
                <th>Action</th>
                <th>Target</th>
              </tr>
            </thead>
            <tbody>
              {recentAudit.length === 0 && (
                <tr>
                  <td colSpan={5} style={{ color: 'var(--muted)' }}>No audit entries recorded yet.</td>
                </tr>
              )}
              {recentAudit.map((item) => (
                <tr key={item.id}>
                  <td className="mono">{new Date(item.occurredAt).toLocaleString()}</td>
                  <td><span className="pill pill-info">{item.sourceApp}</span></td>
                  <td>{item.actorName}</td>
                  <td className="mono">{item.action}</td>
                  <td className="mono">{auditTarget(item)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
