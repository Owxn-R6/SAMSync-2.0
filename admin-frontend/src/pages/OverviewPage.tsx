import React, { useEffect, useState, useCallback } from 'react';
import { Link } from 'react-router-dom';
import { ExternalLink, RefreshCw } from 'lucide-react';
import { isLockedError } from '../hooks/useDataMode';
import { adminApi } from '../api/adminApi';
import { ENTRIES, GROUPS } from '../components/nav';
import { useReconnectCount } from '../api/connection';
import { auditTarget } from '../utils/auditTarget';
import { appLabel } from '../utils/appLabel';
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
  const [connectionsCount, setConnectionsCount] = useState<number | null>(0);
  const [recentAudit, setRecentAudit] = useState<AuditLogItem[]>([]);

  const fetchCounts = useCallback(
    () =>
      Promise.all([
        adminApi.get<AdminUser[]>('/api/users'),
        adminApi.get<{ pendingCount: number; requests: AccessRequest[] }>('/api/users/access-requests'),
        adminApi.get<{ clients: ApiClientSummary[] }>('/api/api-clients'),
        adminApi.get<{ rules: AutomationRule[] }>('/api/automation/overview'),
        // Issue #784: locked while live data is, which mustn't blank the other counts
        adminApi.get<{ connections: PlatformConnection[] }>('/api/connections').catch((e) => {
          if (isLockedError(e)) return null;
          throw e;
        }),
        adminApi.get<{ items: AuditLogItem[] }>('/api/audit?limit=8'),
      ])
        .then(([users, reqs, clientsRes, autoRes, connRes, auditRes]) => {
          setUsersCount(users.filter((u) => u.isActive).length);
          setPendingCount(reqs.pendingCount ?? 0);
          setClientsCount(clientsRes.clients.filter((c) => c.isActive).length);
          setRulesCount(autoRes.rules.filter((r) => r.isEnabled).length);
          setConnectionsCount(connRes ? connRes.connections.filter((c) => c.isEnabled).length : null);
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

  // What each group's card says about it, from what the page has already loaded
  const status: Record<string, string> = {
    people: `${usersCount} active staff accounts · ${clientsCount} active API keys`,
    integrations: connectionsCount === null ? 'Locked while live data is' : `${connectionsCount} connections switched on`,
    automation: `${rulesCount} rules switched on`,
    content: 'Templates, pages and the choices Sync offers',
    system: health?.mode === 'postgres' ? (health.databaseConnected ? 'Database connected' : 'Database disconnected') : 'Local demo store',
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Overview</h1>
          <p>How Sync and ORBIT are running, and what changed recently. Switches are under Settings.</p>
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

      <div className="card overview-services">
        <div className="card-header">
          <h2 className="card-title">Connected Platform Services</h2>
        </div>
        <div className="overview-pills">
          <span className={`pill ${health?.mode === 'postgres' ? (health.databaseConnected ? 'pill-green' : 'pill-red') : 'pill-info'}`}>
            Database: {health?.mode === 'postgres' ? (health.databaseConnected ? 'PostgreSQL Connected' : 'Disconnected') : 'Local Demo Store'}
          </span>
          <span className={`pill ${health?.autoEngineConfigured ? 'pill-green' : 'pill-amber'}`}>
            Automation Engine: {health?.autoEngineConfigured ? 'Wired' : 'Direct / Demo'}
          </span>
          <span className={`pill ${health?.notifyEngineConfigured ? 'pill-green' : 'pill-muted'}`}>
            Notify Engine: {health?.notifyEngineConfigured ? 'Wired' : 'Not Configured'}
          </span>
          <span className="overview-spacer" />
          {health?.samsyncSiteUrl && (
            <a href={health.samsyncSiteUrl} target="_blank" rel="noreferrer" className="btn btn-sm">
              <span>Open Sync</span>
              <ExternalLink size={12} />
            </a>
          )}
          {health?.orbitSiteUrl && (
            <a href={health.orbitSiteUrl} target="_blank" rel="noreferrer" className="btn btn-sm">
              <span>Open ORBIT</span>
              <ExternalLink size={12} />
            </a>
          )}
        </div>
      </div>

      <div className="overview-groups">
        {GROUPS.map((group) => (
          <section key={group.id} className="card overview-group" aria-labelledby={`overview-${group.id}`}>
            <h2 className="card-title" id={`overview-${group.id}`}>{group.label}</h2>
            <p className="overview-status">
              {loading && group.id !== 'content' && group.id !== 'system' ? 'Loading…' : status[group.id]}
              {group.id === 'people' && pendingCount > 0 && (
                <>
                  {' · '}
                  <Link to="/users?tab=requests">{pendingCount} pending access request(s)</Link>
                </>
              )}
            </p>
            <ul className="overview-links">
              {ENTRIES.filter((e) => e.group === group.id).map((e) => (
                <li key={e.to} className={e.page ? 'overview-part' : undefined}>
                  <Link to={e.to}>{e.label}</Link>
                </li>
              ))}
            </ul>
          </section>
        ))}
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
                  <td colSpan={5} className="muted">No audit entries recorded yet.</td>
                </tr>
              )}
              {recentAudit.map((item) => (
                <tr key={item.id}>
                  <td className="mono">{new Date(item.occurredAt).toLocaleString()}</td>
                  <td><span className="pill pill-info">{appLabel(item.sourceApp)}</span></td>
                  <td>{item.actorName}</td>
                  <td className="mono">{item.action}</td>
                  <td title={`${item.entitySchema}.${item.entityTable}`}>{auditTarget(item)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
