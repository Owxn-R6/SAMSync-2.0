import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import {
  ArrowRight,
  Minus,
  RotateCcw,
  TrendingDown,
  TrendingUp,
} from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useOptionalPageOverride } from '../context/PageContentContext';
import { useToast } from '../context/ToastContext';
import { MyFollowUps } from '../components/MyFollowUps';
import { MyPlanReviews } from '../components/MyPlanReviews';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { DataQualityReport, RoleName, renewalNeedsFollowUp } from '../types';
import { casePriorityRank, casePriorityTone, isUnmappedServiceNowCase } from '../data/caseColumns';
import { defaultHomeScope, HomeScope, isMyAccount, isMyCase, isMyProject, useMe } from '../data/mine';
import { HealthDot } from '../components/HealthDot';
import { byRisk, firedSignals, isAtRisk, useAccountHealth } from '../components/accountHealth';
import { LitBar } from '../components/LitBar';
import { localDate } from '../utils/localDate';
import { DashboardWidgetGrid } from '../components/charts/DashboardWidgetGrid';
import { parsePageLayout } from '../components/charts/dataQueryEngine';
import type { VisualWidgetConfig } from '../components/charts/chartTypes';
import { confirmDialog } from '../components/confirmDialog';

const HOME_DEFAULT_VISUALS: VisualWidgetConfig[] = [
  {
    id: 'home-platform-mix',
    title: 'Customers by Platform',
    subtitle: 'Active managed estate',
    visualType: 'donut',
    dataset: 'accounts',
    groupBy: 'platform',
    aggregation: 'count',
    span: 4,
    palette: 'brand',
    showLegend: true,
  },
  {
    id: 'home-cases-priority',
    title: 'Open Cases by Priority',
    subtitle: 'Click a bar to filter',
    visualType: 'bar',
    dataset: 'cases',
    groupBy: 'priority',
    aggregation: 'count',
    filters: [{ field: 'statusBucket', op: 'eq', value: 'Open' }],
    span: 4,
    palette: 'rag',
    showValues: true,
  },
  {
    id: 'home-renewals-horizon',
    title: 'Renewals by Horizon',
    subtitle: 'Upcoming and expired',
    visualType: 'horizontal-bar',
    dataset: 'renewals',
    groupBy: 'statusBucket',
    aggregation: 'count',
    span: 4,
    palette: 'rag',
  },
];

/** Open cases listed on Home before "Open all" takes over. */
export const HOME_CASE_LIMIT = 6;

/** At-risk accounts listed on Home. */
export const HOME_RISK_LIMIT = 6;

/** Open projects listed on Home. */
export const HOME_PROJECT_LIMIT = 6;

/** HOT escalations listed on Home. */
export const HOME_HOT_LIMIT = 6;

type Section = 'risk' | 'escalations' | 'renewals' | 'cases' | 'projects';

/** What each role's Home shows. Lead and ReadOnly weren't asked for, so they see everything, like Admin. Everyone sees health (#172). */
const HOME_SECTIONS: Record<RoleName, Section[]> = {
  Admin: ['escalations', 'renewals', 'cases', 'projects', 'risk'],
  Lead: ['escalations', 'renewals', 'cases', 'projects', 'risk'],
  ReadOnly: ['escalations', 'renewals', 'cases', 'projects', 'risk'],
  Support: ['cases', 'escalations', 'risk'],
  Consultant: ['cases', 'projects', 'risk'],
  CJT: ['projects', 'renewals', 'risk'],
};

function greeting(hour: number): string {
  if (hour < 12) return 'Good morning';
  if (hour < 18) return 'Good afternoon';
  return 'Good evening';
}

/** ORBIT's saved change since last week (#172): Sync only shows it, never works it out. */
const ScoreTrend: React.FC<{ change: number }> = ({ change }) => {
  const Icon = change > 0 ? TrendingUp : change < 0 ? TrendingDown : Minus;
  const text = change === 0 ? 'No change since last week' : `${change > 0 ? '+' : ''}${change} since last week`;
  return (
    <span className="orbit-trend risk-trend" title={`ORBIT score: ${text}`}>
      <Icon size={12} aria-hidden="true" />
      <span aria-hidden="true">{change > 0 ? `+${change}` : change}</span>
      <span className="sr-only">ORBIT score: {text}</span>
    </span>
  );
};

/** A Home card: a title, a link to the full list, and its rows (or a line saying there are none). */
const Panel: React.FC<{ title: string; to: string; linkText: string; empty: string; children: React.ReactNode }> = ({
  title,
  to,
  linkText,
  empty,
  children,
}) => (
  <div className="card">
    <div className="card-header">
      <h2>{title}</h2>
      <Link className="table-link" to={to} style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4 }}>
        <span>{linkText}</span>
        <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
      </Link>
    </div>
    <div className="card-body">
      {React.Children.toArray(children).length === 0 ? (
        <div className="empty-state" style={{ padding: '16px 12px' }}>
          <p style={{ margin: 0 }}>{empty}</p>
        </div>
      ) : (
        <div className="triage-list">{children}</div>
      )}
    </div>
  </div>
);

export const HomePage: React.FC = () => {
  const { isAuthenticatedMode, currentUserName, role, user, can } = useRole();
  const data = useSamSyncData();
  const { mappings, resetDemoData } = data;
  const { showToast } = useToast();
  const me = useMe();
  const seesDataQuality = can('dataquality:read');
  const [dataIssues, setDataIssues] = useState<number | null>(null);
  const reconnects = useReconnectCount();
  useEffect(() => {
    if (!seesDataQuality) return;
    let cancelled = false;
    // No API (local demo) or a failed load just leaves the line off Home.
    apiJson<DataQualityReport>('/data-quality', role)
      .then((r) => !cancelled && setDataIssues(r.total))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [seesDataQuality, role, reconnects]);

  // The Mine / Team choice is kept per user in this browser.
  const scopeKey = `samsync_home_scope:${user?.id ?? 'local'}`;
  const [picked, setPicked] = useState<HomeScope | null>(null);
  const stored = window.localStorage.getItem(scopeKey);
  const scope = picked ?? (stored === 'mine' || stored === 'team' ? stored : defaultHomeScope(role));
  const pickScope = (next: HomeScope) => {
    setPicked(next);
    try {
      window.localStorage.setItem(scopeKey, next);
    } catch {
      // Storage blocked: the choice still applies until the page is left.
    }
  };

  // Charts start folded; opening them is remembered in this browser.
  const [chartsOpen, setChartsOpen] = useState(() => window.localStorage.getItem('samsync_home_charts') === '1');
  const toggleCharts = () => {
    setChartsOpen(!chartsOpen);
    try {
      window.localStorage.setItem('samsync_home_charts', chartsOpen ? '0' : '1');
    } catch {
      // Storage blocked: the choice still applies until the page is left.
    }
  };

  // Everything below reads these lists, so filtering here makes the whole page follow the switch.
  const mine = scope === 'mine';
  const accounts = mine ? data.accounts.filter((a) => isMyAccount(me, a)) : data.accounts;
  const myAccountIds = new Set(accounts.map((a) => a.id));
  const renewals = mine ? data.renewals.filter((r) => myAccountIds.has(r.accountId)) : data.renewals;
  const cases = mine ? data.cases.filter((c) => isMyCase(me, c)) : data.cases;
  const projects = mine ? data.projects.filter((p) => isMyProject(me, p)) : data.projects;
  const health = useAccountHealth(role);

  const now = new Date();
  const today = localDate(now);
  const firstName = currentUserName.split(' ')[0];

  const hotAccounts = accounts.filter((a) => a.isHotCustomer);
  const flaggedRenewals = renewals.filter((r) => r.expired || r.noticeServed);
  // The next renewals still to come, soonest first
  const upcomingRenewals = renewals
    .filter((r) => !r.expired && r.endDate >= today)
    .sort((a, b) => a.endDate.localeCompare(b.endDate))
    .slice(0, 4);
  // Issue #136: renewal follow-ups due in the next 14 days or overdue, most overdue first
  const soon = localDate(new Date(now.getTime() + 14 * 86_400_000));
  const renewalActions = renewals
    .filter((r) => renewalNeedsFollowUp(r) && r.nextActionDue! <= soon)
    .sort((a, b) => a.nextActionDue!.localeCompare(b.nextActionDue!));
  // Most urgent first, then the longest open. Vendor cases are left out like on HOT (#419): they track our own case
  const openCases = cases
    .filter((c) => c.isActive && !c.isVendorCase && !isUnmappedServiceNowCase(c))
    .sort((a, b) => casePriorityRank(a.priority) - casePriorityRank(b.priority) || (a.openedAt ?? '').localeCompare(b.openedAt ?? ''));
  const shownCases = openCases.slice(0, HOME_CASE_LIMIT);
  const pendingMappings = mappings.filter((m) => m.status === 'Pending');
  const activeProjects = projects.filter((p) => p.status !== 'Completed');
  // ORBIT's Red and Amber customers, lowest score first, then unscored ones with warning signs. Retired customers are left out
  const atRisk = accounts
    .filter((a) => !a.isRetired && health[a.id] && isAtRisk(health[a.id]))
    .map((a) => ({ account: a, health: health[a.id] }))
    .sort((x, y) => byRisk(x.health, y.health));
  const sections = HOME_SECTIONS[role] ?? HOME_SECTIONS.ReadOnly;
  const shows = (section: Section) => sections.includes(section);
  const attention =
    (shows('escalations') ? hotAccounts.length : 0) +
    (shows('renewals') ? flaggedRenewals.length : 0) +
    (shows('cases') ? openCases.length : 0);
  const attentionAreas = sections
    .flatMap((x) => (x === 'escalations' ? ['HOT escalations'] : x === 'renewals' ? ['renewals'] : x === 'cases' ? ['open cases'] : []))
    .join(', ');

  const handleReset = async () => {
    if (!(await confirmDialog({ title: 'Reset sample data?', message: "All local browser edits will be replaced by the initial sample dataset. This can't be undone.", confirmLabel: 'Reset data', danger: true }))) return;
    resetDemoData();
    showToast('Workspace reset to initial sample data', 'info');
  };

  const kpis = [
    { section: 'escalations', to: '/hot', label: 'HOT escalations', value: hotAccounts.length, total: accounts.length, sub: `Of ${accounts.length} ${mine ? 'of your' : 'managed'} customers`, alert: 'dot-red' },
    { section: 'renewals', to: '/reporting', label: 'Renewals to watch', value: flaggedRenewals.length, sub: 'Expired or notice served', alert: 'dot-amber' },
    { section: 'cases', to: '/cases', label: 'Open support cases', value: openCases.length, sub: `${pendingMappings.length} ServiceNow mappings pending`, alert: 'dot-amber' },
    { section: 'projects', to: '/consultancy', label: 'Active projects', value: activeProjects.length, total: projects.length, sub: `${projects.length} projects in total`, alert: null },
  ].filter((k) => shows(k.section as Section));

  const pageOverride = useOptionalPageOverride('/');
  const homeLayout = useMemo(() => parsePageLayout(pageOverride?.layoutJson), [pageOverride?.layoutJson]);
  const showVisuals = !(homeLayout?.hiddenSections ?? []).includes('visuals');
  const homeBundle = useMemo(
    () => ({
      accounts,
      cases,
      renewals,
      projects,
      tasks: data.tasks ?? [],
      servers: data.servers ?? [],
    }),
    [accounts, cases, renewals, projects, data.tasks, data.servers]
  );

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>
            {greeting(now.getHours())}, {firstName}
          </h1>
          <p className="page-desc">
            {now.toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' })} &bull;{' '}
            {attention === 0 ? 'Nothing needs your attention right now.' : `${attention} item${attention === 1 ? '' : 's'} need attention across ${attentionAreas}.`}
          </p>
          {seesDataQuality && dataIssues !== null && (
            <p className="page-desc">
              <Link className="table-link" to="/data-quality">
                Data quality: {dataIssues} issue{dataIssues === 1 ? '' : 's'}
              </Link>
            </p>
          )}
        </div>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 8 }}>
          <div role="group" aria-label="Whose work to show" style={{ display: 'flex', gap: 4 }}>
            {(['mine', 'team'] as const).map((s) => (
              <button
                key={s}
                type="button"
                className={`btn${scope === s ? ' btn-primary' : ''}`}
                aria-pressed={scope === s}
                onClick={() => pickScope(s)}
              >
                {s === 'mine' ? 'Mine' : 'Team'}
              </button>
            ))}
          </div>
          {!isAuthenticatedMode && (
            <button type="button" className="btn" onClick={handleReset} title="Reset local browser edits back to initial sample data">
              <RotateCcw size={16} strokeWidth={1.5} aria-hidden="true" />
              <span>Reset demo data</span>
            </button>
          )}
        </div>
      </div>

      <div className="kpi-grid">
        {kpis.map((k) => (
          <Link key={k.label} to={k.to} className="kpi-card">
            <div className="kpi-label">
              <span>{k.label}</span>
              {k.alert && <span className={`status-dot ${k.value > 0 ? k.alert : 'dot-green'}`} aria-hidden="true" />}
            </div>
            <div className="kpi-value">{k.value}</div>
            {k.total !== undefined && <LitBar value={k.value} total={k.total} />}
            <div className="kpi-sub">{k.sub}</div>
          </Link>
        ))}
      </div>

      <div className="home-mine">
        <MyFollowUps />
        <MyPlanReviews />
      </div>

      {showVisuals && accounts.length > 0 && (
        <div style={{ marginBottom: 16 }}>
          <button type="button" className="btn btn-sm" aria-expanded={chartsOpen} onClick={toggleCharts}>
            {chartsOpen ? 'Hide charts' : 'Show charts'}
          </button>
          {chartsOpen && (
            <DashboardWidgetGrid
              title="Visual overview"
              widgets={HOME_DEFAULT_VISUALS}
              bundle={homeBundle}
              compact={homeLayout?.density === 'compact'}
            />
          )}
        </div>
      )}

      <div className="home-panels">
        {shows('risk') && (
          <Panel title="At risk" to="/accounts" linkText="All customers" empty="No customers at risk">
            {atRisk.slice(0, HOME_RISK_LIMIT).map(({ account, health: h }) => (
              <Link key={account.id} to={`/accounts/${account.id}`} className="triage-item">
                <div>
                  <div className="triage-item-title">{account.name}</div>
                  <div className="triage-item-meta">{firedSignals(h).map((x) => x.label).join(' \u2022 ') || 'Low health score in ORBIT'}</div>
                </div>
                {h.rag && typeof h.trend === 'number' && <ScoreTrend change={h.trend} />}
                {h.rag && <HealthDot health={h} />}
              </Link>
            ))}
          </Panel>
        )}

        {shows('cases') && (
          <Panel title="Open support cases" to="/cases" linkText="All cases" empty="No open support cases">
            {shownCases.map((c) => (
              <Link key={c.id} to={`/cases/${c.id}`} className="triage-item">
                <div>
                  <div className="triage-item-title">
                    <span className="mono-id" style={{ marginRight: 8 }}>{c.caseNumber}</span>
                    {c.shortDescription}
                  </div>
                  <div className="triage-item-meta">
                    {c.accountName} &bull; Assigned: {c.assignedUser}
                  </div>
                </div>
                <span className="status-inline">
                  <span className={`status-dot ${casePriorityTone(c.priority) === 'gray' ? 'dot-muted' : `dot-${casePriorityTone(c.priority)}`}`} aria-hidden="true" />
                  <span className="mono-id">{c.priority}</span>
                </span>
              </Link>
            ))}
            {openCases.length > shownCases.length && (
              <Link key="all" to="/cases" className="table-link" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4, padding: '8px 12px' }}>
                <span>Open all {openCases.length} cases</span>
                <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
              </Link>
            )}
            {pendingMappings.length > 0 && (
              <Link key="mappings" to="/mappings" className="triage-item">
                <div>
                  <div className="triage-item-title">ServiceNow mappings</div>
                  <div className="triage-item-meta">
                    {pendingMappings.length} ServiceNow account{pendingMappings.length === 1 ? '' : 's'} waiting to be mapped
                  </div>
                </div>
                <span className="status-inline">
                  <span className="status-dot dot-amber" aria-hidden="true" />
                  <span>Map</span>
                </span>
              </Link>
            )}
          </Panel>
        )}

        {shows('projects') && (
          <Panel title="Open projects" to="/consultancy" linkText="All projects" empty="No open projects">
            {activeProjects.slice(0, HOME_PROJECT_LIMIT).map((p) => (
              <Link key={p.id} to={`/consultancy/${p.id}`} className="triage-item">
                <div>
                  <div className="triage-item-title">{p.projectName}</div>
                  <div className="triage-item-meta">
                    {p.accountName} &bull; {p.workType} &bull; {p.consultant}
                  </div>
                </div>
                <span className="badge">{p.status}</span>
              </Link>
            ))}
            {activeProjects.length > HOME_PROJECT_LIMIT && (
              <Link key="all" to="/consultancy" className="table-link" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4, padding: '8px 12px' }}>
                <span>Open all {activeProjects.length} projects</span>
                <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
              </Link>
            )}
          </Panel>
        )}

        {shows('escalations') && (
          <Panel title="HOT escalations" to="/hot" linkText="HOT Customers" empty="No HOT customer escalations">
            {hotAccounts.slice(0, HOME_HOT_LIMIT).map((acc) => (
              <Link key={acc.id} to={`/accounts/${acc.id}`} className="triage-item">
                <div>
                  <div className="triage-item-title">{acc.name}</div>
                  <div className="triage-item-meta">
                    {acc.hotEscalationLevel ?? 'Priority Watch'} &bull; Support: {acc.samSupportOwner}
                  </div>
                </div>
                <span className="status-inline">
                  <span className="status-dot dot-red" aria-hidden="true" />
                  <span>HOT</span>
                </span>
              </Link>
            ))}
            {hotAccounts.length > HOME_HOT_LIMIT && (
              <Link key="all" to="/hot" className="table-link" style={{ fontSize: 12.5, display: 'inline-flex', alignItems: 'center', gap: 4, padding: '8px 12px' }}>
                <span>See all {hotAccounts.length} HOT customers</span>
                <ArrowRight size={14} strokeWidth={1.5} aria-hidden="true" />
              </Link>
            )}
          </Panel>
        )}

        {shows('renewals') && (
          <Panel title="Renewal follow-ups" to="/reporting" linkText="Full report" empty="No renewal follow-ups due">
            {renewalActions.slice(0, 5).map((ren) => (
              <Link key={ren.id} to={`/accounts/${ren.accountId}?tab=renewals`} className="triage-item">
                <div>
                  <div className="triage-item-title">{ren.accountName}</div>
                  <div className="triage-item-meta">
                    {ren.nextAction || 'Follow up'} &bull; {ren.ownerName || 'No owner'}
                  </div>
                </div>
                <span className={`badge ${ren.nextActionDue! < today ? 'badge-red' : 'badge-amber'}`}>
                  {ren.nextActionDue! < today ? 'Overdue' : 'Due'} {ren.nextActionDue}
                </span>
              </Link>
            ))}
          </Panel>
        )}

        {shows('renewals') && (
          <Panel title="Upcoming renewals" to="/reporting" linkText="Full report" empty="No renewals coming up">
            {upcomingRenewals.map((ren) => (
              <Link key={ren.id} to={`/accounts/${ren.accountId}?tab=renewals`} className="triage-item">
                <div>
                  <div className="triage-item-title">{ren.accountName}</div>
                  <div className="triage-item-meta">
                    Ends <span className="mono-id">{ren.endDate}</span> &bull; {ren.licenseCount.toLocaleString()} licenses
                  </div>
                </div>
                {ren.noticeServed && <span className="badge badge-amber">Notice served</span>}
              </Link>
            ))}
          </Panel>
        )}
      </div>

    </div>
  );
};
