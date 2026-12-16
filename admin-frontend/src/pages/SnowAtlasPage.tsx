import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { BookOpen, Pencil, Play, Plus, RefreshCw, Satellite, X, Zap } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { AccountOption, ConnectorTestResponse, DatasetPollResult } from '../types';
import {
  bandPill,
  baseUrlFor,
  clampTarget,
  connectionState,
  DEFAULT_REPORTING_DAYS,
  DEFAULT_TARGET_PCT,
  DEMO_REGION,
  DEMO_TENANTS,
  demoDetails,
  HealthSummary,
  isValidTenantId,
  PERMISSIONS,
  regionLabel,
  REPORTING_DAYS,
  settingsJson,
  SNOW_ATLAS_REGIONS,
  SnowAtlasCustomer,
  SnowAtlasListResponse,
  SnowAtlasStep,
  TECHNICAL_HEALTH,
  TEST_STEPS,
  testVerdict,
  trendText,
  VERDICT_TEXT,
} from './snowAtlas';

interface SnowAtlasPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

type TestOutcome = { steps: SnowAtlasStep[]; succeeded: boolean; message: string } | 'waiting' | null;

function when(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleString();
}

const stepMark: Record<string, string> = { ok: '✓', bad: '✕', skip: '–' };

const StepList: React.FC<{ outcome: TestOutcome }> = ({ outcome }) => {
  if (!outcome) return null;
  const steps: SnowAtlasStep[] =
    outcome === 'waiting' ? TEST_STEPS.map((name) => ({ name, permission: null, required: false, state: 'wait', text: 'Checking…' })) : outcome.steps;
  const verdict = outcome === 'waiting' ? null : testVerdict(outcome.steps, outcome.succeeded);
  return (
    <div className="atlas-steps" aria-live="polite">
      {steps.map((s) => (
        <div key={s.name} className={`atlas-step atlas-step-${s.state}`}>
          <span className="atlas-step-mark">{stepMark[s.state] ?? '…'}</span>
          <strong>{s.name}</strong>
          <small>
            {s.text}
            {s.state === 'bad' && s.permission ? (
              <>
                {' '}
                <code>{s.permission}</code>
              </>
            ) : null}
          </small>
        </div>
      ))}
      {verdict && (
        <p className={`atlas-verdict atlas-verdict-${verdict}`}>{outcome !== 'waiting' && outcome.steps.length ? VERDICT_TEXT[verdict] : outcome !== 'waiting' ? outcome.message : ''}</p>
      )}
    </div>
  );
};

const HealthDetail: React.FC<{ summary: HealthSummary }> = ({ summary }) => (
  <div className="atlas-health">
    <div className="atlas-parts">
      {(summary.parts ?? []).map((p) => (
        <div key={p.key} className="atlas-part">
          <div className="atlas-part-head">
            <strong>{p.name}</strong>
            <span className="tabular">{p.got === null ? 'not counted' : `${p.got} / ${p.max}`}</span>
          </div>
          <div className="atlas-bar" aria-hidden="true">
            <span style={{ width: `${p.got === null ? 0 : Math.max(0, Math.min(100, (100 * p.got) / p.max))}%` }} />
          </div>
          <small>{p.note}</small>
        </div>
      ))}
    </div>

    {(summary.fixes ?? []).length > 0 && (
      <div className="atlas-fixes">
        <h4>What to fix</h4>
        {(summary.fixes ?? []).map((f) => (
          <div key={f.key} className="atlas-fix">
            <span className={`pill ${f.level === 'red' ? 'pill-red' : f.level === 'amber' ? 'pill-amber' : 'pill-muted'}`}>{f.points > 0 ? `+${f.points}` : 'note'}</span>
            <span>{f.text}</span>
          </div>
        ))}
      </div>
    )}

    <div className="atlas-lists">
      {(summary.extenders ?? []).length > 0 && (
        <div>
          <h4>Extenders{summary.latestExtender ? ` (newest release ${summary.latestExtender})` : ''}</h4>
          {(summary.extenders ?? []).map((x) => (
            <div key={x.name} className="atlas-row">
              <strong>{x.name}</strong>
              <small>
                {x.disabled ? 'switched off' : x.status || 'not reporting'}
                {x.release ? ` · ${x.release}` : ''}
                {x.lastHeartbeat ? ` · heartbeat ${when(x.lastHeartbeat)}` : ''}
              </small>
            </div>
          ))}
        </div>
      )}
      {(summary.connectors ?? []).length > 0 && (
        <div>
          <h4>Connectors</h4>
          {(summary.connectors ?? []).map((x) => (
            <div key={`${x.kind}-${x.name}`} className="atlas-row">
              <strong>{x.name}</strong>
              <small>
                {x.kind} · {x.settings ? `${x.settings}, ` : ''}
                {x.sync}
                {x.lastSync ? ` · last sync ${when(x.lastSync)}` : ''}
              </small>
            </div>
          ))}
        </div>
      )}
      {(summary.agentVersions ?? []).length > 0 && (
        <div>
          <h4>Agent versions</h4>
          {(summary.agentVersions ?? []).map((a) => (
            <div key={a.version} className="atlas-row">
              <strong>{a.version}</strong>
              <small>
                {a.devices.toLocaleString()} devices ({a.pct}%){a.current ? ` · ${a.current}` : ''} · {a.supportLabel}
              </small>
            </div>
          ))}
        </div>
      )}
    </div>
  </div>
);

export const SnowAtlasPage: React.FC<SnowAtlasPageProps> = ({ onToast }) => {
  const [data, setData] = useState<SnowAtlasListResponse | null>(null);
  const [accounts, setAccounts] = useState<AccountOption[]>([]);
  const [loading, setLoading] = useState(true);
  const [openId, setOpenId] = useState<string | null>(null);
  const [busy, setBusy] = useState<Record<string, 'test' | 'read'>>({});
  const [rowTests, setRowTests] = useState<Record<string, TestOutcome>>({});

  // The add/change form
  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<SnowAtlasCustomer | null>(null);
  const [accountId, setAccountId] = useState('');
  const [region, setRegion] = useState<string>(SNOW_ATLAS_REGIONS[0][0]);
  const [tenantId, setTenantId] = useState('');
  const [clientId, setClientId] = useState('');
  const [clientSecret, setClientSecret] = useState('');
  const [replaceSecret, setReplaceSecret] = useState(false);
  const [targetPct, setTargetPct] = useState(DEFAULT_TARGET_PCT);
  const [reportingDays, setReportingDays] = useState<number>(DEFAULT_REPORTING_DAYS);
  const [formError, setFormError] = useState<string | null>(null);
  const [formTest, setFormTest] = useState<TestOutcome>(null);
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [list, conns] = await Promise.all([
        adminApi.get<SnowAtlasListResponse>('/api/snow-atlas'),
        adminApi.get<{ accounts: AccountOption[] }>('/api/connections'),
      ]);
      setData(list);
      setAccounts(conns.accounts ?? []);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Could not load Snow Atlas connections.', 'error');
    } finally {
      setLoading(false);
    }
  }, [onToast]);

  useEffect(() => {
    void load();
  }, [load]);

  const customers = useMemo(() => data?.customers ?? [], [data]);
  const scored = customers.filter((c) => typeof c.health?.summary.score === 'number');
  const needAttention = customers.filter((c) => connectionState(c)[0] !== 'pill-green' || c.health?.summary.band === 'red').length;
  const average = scored.length ? Math.round(scored.reduce((n, c) => n + (c.health!.summary.score as number), 0) / scored.length) : null;
  const usedAccounts = new Set(customers.map((c) => c.accountId).filter((id): id is string => !!id && id !== editing?.accountId));
  const storedSecret = !!editing?.hasCredentials && !replaceSecret;

  const resetForm = (c: SnowAtlasCustomer | null) => {
    setEditing(c);
    setAccountId(c?.accountId ?? '');
    setRegion(c?.region ?? SNOW_ATLAS_REGIONS[0][0]);
    setTenantId(c?.tenantId ?? '');
    setClientId(c?.clientIdDisplay ?? '');
    setClientSecret('');
    setReplaceSecret(!c?.hasCredentials);
    setTargetPct(c?.targetPct ?? DEFAULT_TARGET_PCT);
    setReportingDays(c?.reportingDays ?? DEFAULT_REPORTING_DAYS);
    setFormError(null);
    setFormTest(null);
    setFormOpen(true);
  };

  // What's typed, checked the same way the API will check it. Null means it's fine
  const formProblem = (): string | null => {
    if (!accountId) return 'Choose the customer.';
    if (!isValidTenantId(tenantId.trim())) return tenantId.trim() ? "That tenant ID has characters it shouldn't." : 'Fill in the tenant ID.';
    if (!clientId.trim()) return 'Fill in the client ID.';
    if (!storedSecret && !clientSecret.trim()) return 'Paste the client secret.';
    if (storedSecret && editing && clientId.trim() !== (editing.clientIdDisplay ?? '')) return 'A new client ID needs its client secret too.';
    return null;
  };

  const credentials = () => (storedSecret ? null : { clientId: clientId.trim(), clientSecret: clientSecret.trim() });

  const runFormTest = async () => {
    const problem = formProblem();
    if (problem) {
      setFormError(problem);
      return;
    }
    setFormError(null);
    setFormTest('waiting');
    try {
      const r = await adminApi.post<ConnectorTestResponse & { steps?: SnowAtlasStep[] }>('/api/connections/test-draft', {
        connectionId: editing?.connectionId ?? null,
        platformType: 'SnowAtlas',
        baseUrl: baseUrlFor(region),
        authMode: 'OAuthClientCredentials',
        tenantOrSiteKey: tenantId.trim(),
        metadataJson: settingsJson(targetPct, reportingDays),
        credentials: credentials(),
      });
      setFormTest({ steps: r.steps ?? [], succeeded: r.succeeded, message: r.message });
    } catch (err) {
      setFormTest(null);
      setFormError(err instanceof ApiError ? err.message : 'The test could not run.');
    }
  };

  const readNow = useCallback(
    async (c: { connectionId: string; dataset: SnowAtlasCustomer['dataset'] }, quiet = false) => {
      setBusy((b) => ({ ...b, [c.connectionId]: 'read' }));
      try {
        let datasetId = c.dataset?.id;
        if (!datasetId) {
          const ds = await adminApi.post<{ id: string }>(`/api/connections/${c.connectionId}/datasets`, {
            datasetKey: TECHNICAL_HEALTH,
            displayName: 'Technical health',
            direction: 'Inbound',
            pollingIntervalMinutes: 1440,
            isEnabled: true,
          });
          datasetId = ds.id;
        }
        const r = await adminApi.post<DatasetPollResult>(`/api/connections/datasets/${datasetId}/poll`);
        if (!quiet || !r.succeeded) onToast(r.succeeded ? 'Read their Snow Atlas and scored it.' : r.message || 'Snow Atlas could not be read.', r.succeeded ? 'info' : 'error');
      } catch (err) {
        onToast(err instanceof ApiError ? err.message : 'Snow Atlas could not be read.', 'error');
      } finally {
        setBusy((b) => {
          const next = { ...b };
          delete next[c.connectionId];
          return next;
        });
        await load();
      }
    },
    [load, onToast],
  );

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    const problem = formProblem();
    if (problem) {
      setFormError(problem);
      return;
    }
    const account = accounts.find((a) => a.id === accountId);
    setSaving(true);
    setFormError(null);
    try {
      const payload = {
        accountId,
        platformType: 'SnowAtlas',
        displayName: `${account?.name ?? 'Customer'} · Snow Atlas`,
        baseUrl: baseUrlFor(region),
        tenantOrSiteKey: tenantId.trim(),
        authMode: 'OAuthClientCredentials',
        keyVaultSecretRef: null,
        isSpeShared: false,
        isEnabled: editing?.isEnabled ?? true,
        rateLimitRpm: 60,
        metadataJson: settingsJson(targetPct, reportingDays),
        credentials: credentials(),
      };
      let id = editing?.connectionId;
      if (editing) {
        await adminApi.put(`/api/connections/${editing.connectionId}`, payload);
      } else {
        const created = await adminApi.post<{ id: string }>('/api/connections', payload);
        id = created.id;
      }
      setFormOpen(false);
      onToast(editing ? 'Saved. Reading their Snow Atlas again…' : 'Connected. Reading their Snow Atlas…');
      // Saving connects them and reads their health straight away, as in ORBIT
      await readNow({ connectionId: id!, dataset: editing?.dataset ?? null }, true);
    } catch (err) {
      setFormError(err instanceof ApiError ? err.message : 'Save failed.');
    } finally {
      setSaving(false);
    }
  };

  const testRow = async (c: SnowAtlasCustomer) => {
    setBusy((b) => ({ ...b, [c.connectionId]: 'test' }));
    setRowTests((t) => ({ ...t, [c.connectionId]: 'waiting' }));
    setOpenId(c.connectionId);
    try {
      const r = await adminApi.post<ConnectorTestResponse & { steps?: SnowAtlasStep[] }>(`/api/connections/${c.connectionId}/test`);
      setRowTests((t) => ({ ...t, [c.connectionId]: { steps: r.steps ?? [], succeeded: r.succeeded, message: r.message } }));
    } catch (err) {
      setRowTests((t) => ({ ...t, [c.connectionId]: null }));
      onToast(err instanceof ApiError ? err.message : 'The test could not run.', 'error');
    } finally {
      setBusy((b) => {
        const next = { ...b };
        delete next[c.connectionId];
        return next;
      });
      await load();
    }
  };

  const fillDemo = (key: string) => {
    const d = demoDetails(key);
    setRegion(DEMO_REGION);
    setTenantId(d.tenantId);
    setClientId(d.clientId);
    setClientSecret(d.clientSecret);
    setReplaceSecret(true);
    setFormError(null);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Snow Atlas</h1>
          <p>
            Each customer's Snow Atlas connection, its step-by-step test and ORBIT's technical health score. Read only: counts and statuses
            are kept, never device names or users. Every connected customer is read once a day.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button type="button" className="btn" onClick={() => void load()} disabled={loading}>
            <RefreshCw size={14} />
            <span>Refresh</span>
          </button>
          <button type="button" className="btn btn-primary" onClick={() => resetForm(null)}>
            <Plus size={15} />
            <span>Connect a customer</span>
          </button>
        </div>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Customers connected</div>
          <div className="kpi-value tabular">{customers.length}</div>
          <div className="kpi-sub">{scored.length} with a score</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Average health</div>
          <div className="kpi-value tabular">{average ?? '—'}</div>
          <div className="kpi-sub">out of 100</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Need attention</div>
          <div className="kpi-value tabular">{needAttention}</div>
          <div className="kpi-sub">can't be read, or scored red</div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <div className="card-title">
            <Satellite size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
            Customers
          </div>
        </div>
        {!loading && customers.length === 0 ? (
          <div className="banner banner-info" style={{ margin: 16 }}>
            No customer is connected yet. Choose <strong>Connect a customer</strong>. To try it without a real tenant, pick the made-up Snow Atlas.
          </div>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Customer</th>
                  <th>Region · tenant</th>
                  <th>Connection</th>
                  <th>Health</th>
                  <th>Last read</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {customers.map((c) => {
                  const [stateClass, stateText] = connectionState(c);
                  const s = c.health?.summary;
                  const isOpen = openId === c.connectionId;
                  const working = busy[c.connectionId];
                  return (
                    <React.Fragment key={c.connectionId}>
                      <tr>
                        <td>
                          <button type="button" className="link-button" onClick={() => setOpenId(isOpen ? null : c.connectionId)} aria-expanded={isOpen}>
                            <strong>{c.accountName ?? c.connectionName}</strong>
                          </button>
                        </td>
                        <td>
                          <div>{regionLabel(c.region)}</div>
                          <small className="mono">{c.tenantId}</small>
                        </td>
                        <td>
                          <span className={`pill ${stateClass}`} title={c.dataset?.lastError ?? c.lastError ?? undefined}>
                            {working === 'test' ? 'Testing…' : working === 'read' ? 'Reading…' : stateText}
                          </span>
                        </td>
                        <td>
                          {typeof s?.score === 'number' ? (
                            <>
                              <span className={`pill ${bandPill(s.band)}`}>
                                <span className="tabular">{s.score}</span>
                              </span>{' '}
                              <small>{trendText(s.trend)}</small>
                              {s.capped ? <small> · held under green until the target is met</small> : null}
                            </>
                          ) : (
                            <span className="pill pill-muted">{c.health ? 'Not enough to score' : '—'}</span>
                          )}
                        </td>
                        <td>
                          <small>{when(c.health?.checkedAt ?? c.dataset?.lastPolledAt)}</small>
                        </td>
                        <td style={{ whiteSpace: 'nowrap' }}>
                          <button type="button" className="btn btn-sm" disabled={!!working} onClick={() => void testRow(c)} title="Test connection (changes nothing)">
                            <Zap size={13} />
                            <span>Test</span>
                          </button>{' '}
                          <button type="button" className="btn btn-sm" disabled={!!working || !c.hasCredentials} onClick={() => void readNow(c)} title="Read their health now">
                            <Play size={13} />
                            <span>Read now</span>
                          </button>{' '}
                          <button type="button" className="btn btn-sm" onClick={() => resetForm(c)} aria-label={`Change ${c.accountName ?? c.connectionName}`}>
                            <Pencil size={13} />
                          </button>
                        </td>
                      </tr>
                      {isOpen && (
                        <tr className="atlas-detail-row">
                          <td colSpan={6}>
                            {rowTests[c.connectionId] ? <StepList outcome={rowTests[c.connectionId]} /> : null}
                            {c.dataset?.lastPollStatus && c.dataset.lastPollStatus !== 'Succeeded' && c.dataset.lastError ? (
                              <div className="banner banner-warn">Last read: {c.dataset.lastError}</div>
                            ) : null}
                            {s ? (
                              <>
                                <p className="atlas-summary">
                                  {typeof s.reportingPct === 'number'
                                    ? `${Math.floor(s.reportingPct)}% of ${(s.devices ?? 0).toLocaleString()} active devices reported in the last ${s.days ?? c.reportingDays} days (target ${s.target ?? c.targetPct}%).`
                                    : 'No device counts yet.'}
                                  {s.old90 ? ` ${s.old90.toLocaleString()} devices haven't been seen for 90+ days.` : ''}
                                </p>
                                <HealthDetail summary={s} />
                              </>
                            ) : (
                              <p className="atlas-summary">Not read yet. Choose Read now.</p>
                            )}
                            {c.history.filter((h) => h.score !== null).length > 1 && (
                              <div className="atlas-history" aria-label="Daily score, last 90 days">
                                {c.history
                                  .filter((h) => h.score !== null)
                                  .map((h) => (
                                    <span key={h.date} title={`${h.date}: ${h.score}`} style={{ height: `${Math.max(4, h.score as number)}%` }} />
                                  ))}
                              </div>
                            )}
                          </td>
                        </tr>
                      )}
                    </React.Fragment>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {formOpen && (
        <div className="modal-backdrop">
          <div className="modal modal-wide">
            <div className="modal-header">
              <h2>
                <Satellite size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />
                {editing ? `Snow Atlas for ${editing.accountName ?? editing.connectionName}` : 'Connect a customer to Snow Atlas'}
              </h2>
              <button type="button" className="btn btn-sm" onClick={() => setFormOpen(false)} aria-label="Close">
                <X size={14} />
              </button>
            </div>
            <form onSubmit={(e) => void save(e)}>
              <p className="atlas-hint">
                In the customer's Snow Atlas: <strong>Settings › Application registrations › New</strong>, give it the read permissions below, then paste its
                details here.
              </p>
              <div className="form-grid">
                <div className="field">
                  <label htmlFor="atlas-account">Customer</label>
                  <select id="atlas-account" value={accountId} onChange={(e) => setAccountId(e.target.value)} disabled={!!editing}>
                    <option value="">Choose the customer</option>
                    {accounts.map((a) => (
                      <option key={a.id} value={a.id} disabled={usedAccounts.has(a.id)}>
                        {a.name}
                        {a.code ? ` (${a.code})` : ''}
                        {usedAccounts.has(a.id) ? ' · already connected' : ''}
                      </option>
                    ))}
                  </select>
                </div>
                <div className="field">
                  <label htmlFor="atlas-region">Region</label>
                  <select id="atlas-region" value={region} onChange={(e) => setRegion(e.target.value)}>
                    {SNOW_ATLAS_REGIONS.map(([r, n]) => (
                      <option key={r} value={r}>
                        {n} · {r}.snowsoftware.io
                      </option>
                    ))}
                    <option value={DEMO_REGION}>Made-up Snow Atlas (demo data)</option>
                  </select>
                </div>
                <div className="field">
                  <label htmlFor="atlas-tenant">Tenant ID</label>
                  <input id="atlas-tenant" value={tenantId} onChange={(e) => setTenantId(e.target.value)} autoComplete="off" spellCheck={false} placeholder="From Snow Atlas › Settings › Tenant" />
                </div>
                <div className="field">
                  <label htmlFor="atlas-client">Client ID</label>
                  <input id="atlas-client" value={clientId} onChange={(e) => setClientId(e.target.value)} autoComplete="off" spellCheck={false} placeholder="From the application registration" />
                </div>
                <div className="field">
                  <label htmlFor="atlas-secret">Client secret</label>
                  {storedSecret ? (
                    <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
                      <span className="mono">••••••••••••</span>
                      <button type="button" className="btn btn-sm" onClick={() => setReplaceSecret(true)}>
                        Replace
                      </button>
                    </div>
                  ) : (
                    <input
                      id="atlas-secret"
                      type="password"
                      value={clientSecret}
                      onChange={(e) => setClientSecret(e.target.value)}
                      autoComplete="new-password"
                      placeholder="Paste once: it's stored encrypted and never shown again"
                    />
                  )}
                </div>
                <div className="field">
                  <label htmlFor="atlas-target">Check-in target (% of devices reporting)</label>
                  <input id="atlas-target" type="number" min={1} max={100} value={targetPct} onChange={(e) => setTargetPct(clampTarget(Number(e.target.value)))} />
                </div>
                <div className="field">
                  <label htmlFor="atlas-days">Reporting window</label>
                  <select id="atlas-days" value={reportingDays} onChange={(e) => setReportingDays(Number(e.target.value))}>
                    {REPORTING_DAYS.map((d) => (
                      <option key={d} value={d}>
                        {d} days
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              <details className="atlas-more">
                <summary>
                  <BookOpen size={13} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                  Read permissions it needs
                </summary>
                <div className="atlas-perms">
                  {PERMISSIONS.map(([p, what]) => (
                    <div key={p}>
                      <code>{p}</code> <small>{what}</small>
                    </div>
                  ))}
                </div>
              </details>

              {region === DEMO_REGION && (
                <div className="atlas-demo">
                  <small>Fill in a made-up customer:</small>
                  {DEMO_TENANTS.map((k) => (
                    <button key={k} type="button" className="btn btn-sm" onClick={() => fillDemo(k)}>
                      {k}
                    </button>
                  ))}
                </div>
              )}

              {formError && (
                <div className="banner banner-error" role="alert">
                  {formError}
                </div>
              )}
              <StepList outcome={formTest} />

              <div className="modal-footer">
                <span style={{ marginRight: 'auto', fontSize: 12, color: 'var(--text-secondary)' }}>
                  Testing changes nothing. Saving connects them and reads their health.
                </span>
                <button type="button" className="btn" onClick={() => void runFormTest()} disabled={formTest === 'waiting'}>
                  <Zap size={14} />
                  <span>Test connection</span>
                </button>
                <button type="submit" className="btn btn-primary" disabled={saving}>
                  {saving ? 'Saving…' : editing ? 'Save changes' : 'Connect'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
