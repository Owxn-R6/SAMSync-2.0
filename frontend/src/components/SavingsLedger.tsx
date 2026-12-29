import React, { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Pencil, Trash2 } from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { formatDate, localDate } from '../utils/localDate';
import { pounds } from '../utils/renewals';
import { Combobox } from './Combobox';
import { PersonPicker } from './PersonPicker';
import { confirmDialog } from './confirmDialog';

// Issue #550: the savings ledger (GET /api/account-savings/...). Finance data: the API refuses roles without consultancy:finance.

const SAVING_STATUSES = { Identified: 'Identified', InProgress: 'In progress', Realised: 'Realised', Dropped: 'Dropped' } as const;
const SAVING_KINDS = { HardSaving: 'Hard saving', CostAvoidance: 'Cost avoidance' } as const;
type Status = keyof typeof SAVING_STATUSES;
type Kind = keyof typeof SAVING_KINDS;

export interface SavingsTotals {
  potential: number;
  realised: number;
  realisedThisYear: number;
  hardSavingRealised: number;
  costAvoidanceRealised: number;
  count: number;
}

export interface Saving {
  id: string;
  title: string;
  publisher?: string | null;
  product?: string | null;
  kind: Kind;
  status: Status;
  potentialValue?: number | null;
  realisedValue?: number | null;
  realisedOn?: string | null;
  ownerUserId?: string | null;
  ownerName?: string | null;
  sourceNote: string;
}

interface Ledger {
  accountId: string;
  totals: SavingsTotals;
  items: Saving[];
}

interface Summary {
  totals: SavingsTotals;
  accounts: { accountId: string; accountName: string; totals: SavingsTotals }[];
}

type Draft = {
  id?: string;
  title: string;
  publisher: string;
  product: string;
  kind: Kind;
  status: Status;
  potentialValue: string;
  realisedValue: string;
  realisedOn: string;
  ownerUserId: string;
  ownerName: string;
  sourceNote: string;
};

const blank: Draft = { title: '', publisher: '', product: '', kind: 'HardSaving', status: 'Identified', potentialValue: '', realisedValue: '', realisedOn: '', ownerUserId: '', ownerName: '', sourceNote: '' };

const toDraft = (s: Saving): Draft => ({
  id: s.id,
  title: s.title,
  publisher: s.publisher ?? '',
  product: s.product ?? '',
  kind: s.kind,
  status: s.status,
  potentialValue: s.potentialValue == null ? '' : String(s.potentialValue),
  realisedValue: s.realisedValue == null ? '' : String(s.realisedValue),
  realisedOn: s.realisedOn ?? '',
  ownerUserId: s.ownerUserId ?? '',
  ownerName: s.ownerName ?? '',
  sourceNote: s.sourceNote,
});

const money = (v: string) => (v.trim() === '' ? null : Number(v));

const body = (d: Draft) => ({
  title: d.title,
  publisher: d.publisher || null,
  product: d.product || null,
  kind: d.kind,
  status: d.status,
  potentialValue: money(d.potentialValue),
  realisedValue: money(d.realisedValue),
  realisedOn: d.realisedOn || null,
  ownerUserId: d.ownerUserId || null,
  sourceNote: d.sourceNote,
});

const TotalsRow: React.FC<{ totals: SavingsTotals }> = ({ totals }) => {
  const figures: [string, number, string][] = [
    ['Potential', totals.potential, 'Everything not dropped'],
    ['Realised', totals.realised, `${pounds(totals.hardSavingRealised)} hard, ${pounds(totals.costAvoidanceRealised)} avoided`],
    ['Realised this year', totals.realisedThisYear, 'Since 1 January'],
  ];
  return (
    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(160px, 1fr))', gap: 12, marginBottom: 12 }}>
      {figures.map(([label, value, sub]) => (
        <div key={label}>
          <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>{label}</div>
          <div style={{ fontSize: 20, fontWeight: 600 }}>{pounds(value)}</div>
          <div style={{ fontSize: 12, color: 'var(--muted)' }}>{sub}</div>
        </div>
      ))}
    </div>
  );
};

/** One account's ledger, for the account page's Plan tab. Shows nothing to roles without finance access. */
export const SavingsLedgerCard: React.FC<{ accountId: string }> = ({ accountId }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const allowed = can('consultancy:finance');
  const canWrite = can('accounts:write');
  const [ledger, setLedger] = useState<Ledger | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const load = useCallback(
    () =>
      apiJson<Ledger>(`/account-savings/${encodeURIComponent(accountId)}`, role)
        .then((l) => {
          setLedger(l?.totals && Array.isArray(l.items) ? l : null);
          setError('');
        })
        .catch(() => setError("Couldn't load the savings ledger.")),
    [accountId, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    if (allowed) void load();
  }, [allowed, load, reconnects]);

  const run = async (work: () => Promise<Ledger | void>, done: string, failed: string) => {
    if (saving) return false;
    setSaving(true);
    try {
      const result = await work();
      if (result?.totals) setLedger(result);
      else await load();
      setError('');
      showToast(done);
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : failed);
      return false;
    } finally {
      setSaving(false);
    }
  };

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft) return;
    const ok = await run(
      () =>
        apiJson<Ledger>(draft.id ? `/account-savings/${accountId}/${draft.id}` : `/account-savings/${accountId}`, role, {
          method: draft.id ? 'PUT' : 'POST',
          body: body(draft),
        }),
      'Saving saved',
      "The saving wasn't saved."
    );
    if (ok) setDraft(null);
  };

  const remove = async (s: Saving) => {
    if (!(await confirmDialog({ title: 'Delete saving?', message: `"${s.title}" will be deleted from the savings ledger. This can't be undone.`, confirmLabel: 'Delete', danger: true }))) return;
    void run(() => apiJson<void>(`/account-savings/${accountId}/${s.id}`, role, { method: 'DELETE' }), 'Removed from the ledger', "It wasn't removed.");
  };

  if (!allowed) return null;
  const patch = (p: Partial<Draft>) => setDraft((d) => (d ? { ...d, ...p } : d));

  return (
    <div className="card">
      <div className="card-header">
        <h3>Savings ledger ({ledger?.totals.count ?? 0})</h3>
        {canWrite && !draft && (
          <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }} onClick={() => setDraft({ ...blank })}>
            Add saving
          </button>
        )}
      </div>
      <div className="card-body">
        {error && (
          <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
            {error}
          </div>
        )}
        {ledger && <TotalsRow totals={ledger.totals} />}
        {draft && (
          <form onSubmit={save} style={{ marginBottom: 14 }}>
            <div className="form-grid">
              <div className="form-group full">
                <label htmlFor="saving-title">Title</label>
                <input id="saving-title" className="input" required maxLength={200} value={draft.title} onChange={(e) => patch({ title: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="saving-publisher">Publisher</label>
                <input id="saving-publisher" className="input" maxLength={200} value={draft.publisher} onChange={(e) => patch({ publisher: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="saving-product">Product</label>
                <input id="saving-product" className="input" maxLength={200} value={draft.product} onChange={(e) => patch({ product: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="saving-kind">Type</label>
                <Combobox id="saving-kind" className="select" value={draft.kind} onChange={(e) => patch({ kind: e.target.value as Kind })}>
                  {Object.entries(SAVING_KINDS).map(([k, label]) => (
                    <option key={k} value={k}>
                      {label}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="saving-status">Status</label>
                <Combobox
                  id="saving-status"
                  className="select"
                  value={draft.status}
                  onChange={(e) => {
                    const status = e.target.value as Status;
                    // Realising one fills in today, which can be changed
                    patch(status === 'Realised' && !draft.realisedOn ? { status, realisedOn: localDate() } : { status });
                  }}
                >
                  {Object.entries(SAVING_STATUSES).map(([k, label]) => (
                    <option key={k} value={k}>
                      {label}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="saving-potential">Potential (£)</label>
                <input id="saving-potential" type="number" min={0} step="0.01" className="input" value={draft.potentialValue} onChange={(e) => patch({ potentialValue: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="saving-realised">Realised (£)</label>
                <input id="saving-realised" type="number" min={0} step="0.01" className="input" required={draft.status === 'Realised' || draft.realisedOn !== ''}
                  value={draft.realisedValue} onChange={(e) => patch({ realisedValue: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="saving-realised-on">Realised on</label>
                <input id="saving-realised-on" type="date" className="input" required={draft.realisedValue !== ''} value={draft.realisedOn}
                  onChange={(e) => patch({ realisedOn: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="saving-owner">Owner</label>
                <PersonPicker kind="accountPlans" id="saving-owner" emptyLabel="Nobody" userId={draft.ownerUserId} name={draft.ownerName}
                  onChange={(ownerUserId, ownerName) => patch({ ownerUserId, ownerName })} />
              </div>
              <div className="form-group full">
                <label htmlFor="saving-source">Source</label>
                <textarea id="saving-source" className="textarea" rows={2} maxLength={4000} placeholder="Where it came from, e.g. a licence position or review"
                  value={draft.sourceNote} onChange={(e) => patch({ sourceNote: e.target.value })} />
              </div>
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
              <button type="button" className="btn" onClick={() => setDraft(null)}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={saving}>
                {saving ? 'Saving...' : 'Save'}
              </button>
            </div>
          </form>
        )}
        {ledger?.items.length === 0 && <span style={{ color: 'var(--muted)' }}>No savings recorded yet.</span>}
        {ledger && ledger.items.length > 0 && (
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th scope="col">Saving</th>
                  <th scope="col">Status</th>
                  <th scope="col">Potential</th>
                  <th scope="col">Realised</th>
                  <th scope="col">Owner</th>
                  <th scope="col">
                    <span className="sr-only">Actions</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {ledger.items.map((s) => (
                  <tr key={s.id}>
                    <td>
                      <strong>{s.title}</strong>
                      <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                        {[SAVING_KINDS[s.kind], s.publisher, s.product].filter(Boolean).join(' · ')}
                        {s.sourceNote && <div style={{ whiteSpace: 'pre-wrap' }}>{s.sourceNote}</div>}
                      </div>
                    </td>
                    <td>{SAVING_STATUSES[s.status]}</td>
                    <td>{s.potentialValue == null ? '—' : pounds(s.potentialValue)}</td>
                    <td>{s.realisedValue == null ? '—' : `${pounds(s.realisedValue)} on ${formatDate(s.realisedOn)}`}</td>
                    <td>{s.ownerName ?? 'Nobody'}</td>
                    <td style={{ whiteSpace: 'nowrap' }}>
                      {canWrite && (
                        <button type="button" className="btn-icon" aria-label={`Edit ${s.title}`} title="Edit" onClick={() => setDraft(toDraft(s))}>
                          <Pencil size={14} />
                        </button>
                      )}
                      {can('accounts:delete') && (
                        <button type="button" className="btn-icon" aria-label={`Delete ${s.title}`} title="Delete" onClick={() => remove(s)}>
                          <Trash2 size={14} />
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};

/** Every customer's savings, for the Reporting page. Shows nothing to roles without finance access, or when the API can't be reached. */
export const SavingsSummaryCard: React.FC = () => {
  const { role, can } = useRole();
  const allowed = can('consultancy:finance');
  const [summary, setSummary] = useState<Summary | null>(null);
  useEffect(() => {
    if (!allowed) return;
    let live = true;
    apiJson<Summary>('/account-savings/summary', role)
      // Anything without totals (an old API, a stand-in) shows nothing rather than breaking the page
      .then((s) => live && setSummary(s?.totals && Array.isArray(s.accounts) ? s : null))
      .catch(() => live && setSummary(null)); // the rest of the page still works
    return () => {
      live = false;
    };
  }, [allowed, role]);
  if (!allowed || !summary) return null;
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h3>Savings: potential and realised</h3>
      </div>
      <div className="card-body">
        <TotalsRow totals={summary.totals} />
        <p style={{ fontSize: 12.5, color: 'var(--muted)', margin: '0 0 8px' }}>
          {summary.totals.count} saving{summary.totals.count === 1 ? '' : 's'} across {summary.accounts.length} customer
          {summary.accounts.length === 1 ? '' : 's'}. Recorded on each customer's Plan tab.
        </p>
        {summary.accounts.length > 0 && (
          <details>
            <summary style={{ cursor: 'pointer', fontSize: 12.5 }}>Each customer, most realised first</summary>
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th scope="col">Customer</th>
                    <th scope="col">Potential</th>
                    <th scope="col">Realised</th>
                    <th scope="col">Realised this year</th>
                  </tr>
                </thead>
                <tbody>
                  {summary.accounts.map((a) => (
                    <tr key={a.accountId}>
                      <td>
                        <Link to={`/accounts/${a.accountId}?tab=plan`} className="table-link">
                          {a.accountName}
                        </Link>
                      </td>
                      <td>{pounds(a.totals.potential)}</td>
                      <td>{pounds(a.totals.realised)}</td>
                      <td>{pounds(a.totals.realisedThisYear)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </details>
        )}
      </div>
    </div>
  );
};
