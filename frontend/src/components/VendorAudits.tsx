import React, { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { Pencil, Trash2, X } from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { formatDate, localDate } from '../utils/localDate';
import { pounds } from '../utils/renewals';
import { Combobox } from './Combobox';
import { confirmDialog } from './confirmDialog';

// Issue #555: vendor audits (GET /api/vendor-audits/...). Kept in Sync only. The pounds come back null for roles without finance access.

const AUDIT_STATUSES = { Notified: 'Notified', DataCollection: 'Data collection', Review: 'Review', Negotiation: 'Negotiation', Closed: 'Closed' } as const;
type Status = keyof typeof AUDIT_STATUSES;

interface Milestone {
  id: string;
  title: string;
  dueDate: string;
  doneOn?: string | null;
  overdue: boolean;
}

export interface VendorAudit {
  id: string;
  accountId: string;
  publisher: string;
  auditor?: string | null;
  noticeDate: string;
  scope: string;
  status: Status;
  exposureValue?: number | null;
  settledValue?: number | null;
  nextDue?: string | null;
  overdue: number;
  milestones: Milestone[];
}

interface Detail {
  accountId: string;
  canSeeMoney: boolean;
  playbooks: { id: string; name: string }[];
  audits: VendorAudit[];
}

type MilestoneDraft = { id?: string; title: string; dueDate: string; doneOn: string };
type Draft = {
  id?: string;
  publisher: string;
  auditor: string;
  noticeDate: string;
  scope: string;
  status: Status;
  exposureValue: string;
  settledValue: string;
  milestones: MilestoneDraft[];
  playbookId: string;
};

const blank = (): Draft => ({
  publisher: '', auditor: '', noticeDate: localDate(), scope: '', status: 'Notified', exposureValue: '', settledValue: '', milestones: [], playbookId: '',
});

const toDraft = (a: VendorAudit): Draft => ({
  id: a.id,
  publisher: a.publisher,
  auditor: a.auditor ?? '',
  noticeDate: a.noticeDate,
  scope: a.scope,
  status: a.status,
  exposureValue: a.exposureValue == null ? '' : String(a.exposureValue),
  settledValue: a.settledValue == null ? '' : String(a.settledValue),
  milestones: a.milestones.map((m) => ({ id: m.id, title: m.title, dueDate: m.dueDate, doneOn: m.doneOn ?? '' })),
  playbookId: '',
});

const money = (v: string) => (v.trim() === '' ? null : Number(v));

const body = (d: Draft) => ({
  publisher: d.publisher,
  auditor: d.auditor || null,
  noticeDate: d.noticeDate,
  scope: d.scope,
  status: d.status,
  exposureValue: money(d.exposureValue),
  settledValue: money(d.settledValue),
  milestones: d.milestones.map((m) => ({ id: m.id ?? null, title: m.title, dueDate: m.dueDate, doneOn: m.doneOn || null })),
  playbookId: d.id ? null : d.playbookId || null,
});

const nextDueText = (a: VendorAudit) =>
  a.overdue > 0 ? `${a.overdue} overdue` : a.nextDue ? `Next due ${formatDate(a.nextDue)}` : 'No open dates';

/** One account's vendor audits, for the account page's Plan tab. */
export const VendorAuditsCard: React.FC<{ accountId: string }> = ({ accountId }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const canWrite = can('accounts:write');
  const [data, setData] = useState<Detail | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const load = useCallback(
    () =>
      apiJson<Detail>(`/vendor-audits/${encodeURIComponent(accountId)}`, role)
        .then((d) => {
          setData(Array.isArray(d?.audits) ? d : null);
          setError('');
        })
        .catch(() => setError("Couldn't load the vendor audits.")),
    [accountId, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft || saving) return;
    setSaving(true);
    try {
      const path = draft.id ? `/vendor-audits/${accountId}/${draft.id}` : `/vendor-audits/${accountId}`;
      const result = await apiJson<Detail | { playbook?: string | null; detail: Detail }>(path, role, { method: draft.id ? 'PUT' : 'POST', body: body(draft) });
      const detail = result && 'detail' in result ? result.detail : result;
      if (Array.isArray(detail?.audits)) setData(detail);
      else await load();
      setError('');
      setDraft(null);
      // Starting the playbook may have been refused (already running); the audit is saved either way
      showToast(result && 'playbook' in result && result.playbook ? `Audit saved. ${result.playbook}` : 'Audit saved');
    } catch (err) {
      setError(err instanceof Error ? err.message : "The audit wasn't saved.");
    } finally {
      setSaving(false);
    }
  };

  const remove = async (a: VendorAudit) => {
    if (saving || !(await confirmDialog({ title: 'Delete audit?', message: `The ${a.publisher} audit will be deleted. This can't be undone.`, confirmLabel: 'Delete', danger: true }))) return;
    setSaving(true);
    try {
      await apiJson<void>(`/vendor-audits/${accountId}/${a.id}`, role, { method: 'DELETE' });
      await load();
      showToast('Audit deleted');
    } catch (err) {
      setError(err instanceof Error ? err.message : "It wasn't deleted.");
    } finally {
      setSaving(false);
    }
  };

  const patch = (p: Partial<Draft>) => setDraft((d) => (d ? { ...d, ...p } : d));
  const patchMilestone = (i: number, p: Partial<MilestoneDraft>) =>
    setDraft((d) => (d ? { ...d, milestones: d.milestones.map((m, j) => (j === i ? { ...m, ...p } : m)) } : d));
  const seeMoney = data?.canSeeMoney ?? false;

  return (
    <div className="card">
      <div className="card-header">
        <h3>Vendor audits ({data?.audits.length ?? 0})</h3>
        {canWrite && !draft && (
          <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }} onClick={() => setDraft(blank())}>
            Add audit
          </button>
        )}
      </div>
      <div className="card-body">
        {error && (
          <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
            {error}
          </div>
        )}
        {draft && (
          <form onSubmit={save} style={{ marginBottom: 14 }}>
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="audit-publisher">Publisher</label>
                <input id="audit-publisher" className="input" required maxLength={200} value={draft.publisher} onChange={(e) => patch({ publisher: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="audit-auditor">Auditor</label>
                <input id="audit-auditor" className="input" maxLength={200} value={draft.auditor} onChange={(e) => patch({ auditor: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="audit-notice">Notice date</label>
                <input id="audit-notice" type="date" className="input" required value={draft.noticeDate} onChange={(e) => patch({ noticeDate: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="audit-status">Status</label>
                <Combobox id="audit-status" className="select" value={draft.status} onChange={(e) => patch({ status: e.target.value as Status })}>
                  {Object.entries(AUDIT_STATUSES).map(([k, label]) => (
                    <option key={k} value={k}>
                      {label}
                    </option>
                  ))}
                </Combobox>
              </div>
              {seeMoney && (
                <>
                  <div className="form-group">
                    <label htmlFor="audit-exposure">Exposure estimate (£)</label>
                    <input id="audit-exposure" type="number" min={0} step="0.01" className="input" value={draft.exposureValue} onChange={(e) => patch({ exposureValue: e.target.value })} />
                  </div>
                  <div className="form-group">
                    <label htmlFor="audit-settled">Settled (£)</label>
                    <input id="audit-settled" type="number" min={0} step="0.01" className="input" value={draft.settledValue} onChange={(e) => patch({ settledValue: e.target.value })} />
                  </div>
                </>
              )}
              <div className="form-group full">
                <label htmlFor="audit-scope">Scope</label>
                <textarea id="audit-scope" className="textarea" rows={2} maxLength={4000} placeholder="Products, entities and period audited"
                  value={draft.scope} onChange={(e) => patch({ scope: e.target.value })} />
              </div>
              {!draft.id && (data?.playbooks.length ?? 0) > 0 && (
                <div className="form-group">
                  <label htmlFor="audit-playbook">Start a playbook</label>
                  <Combobox id="audit-playbook" className="select" value={draft.playbookId} onChange={(e) => patch({ playbookId: e.target.value })}>
                    <option value="">None</option>
                    {data!.playbooks.map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.name}
                      </option>
                    ))}
                  </Combobox>
                </div>
              )}
            </div>
            <fieldset style={{ border: 0, padding: 0, margin: '0 0 10px' }}>
              <legend style={{ fontSize: 13, fontWeight: 600, marginBottom: 6 }}>Key dates</legend>
              {draft.milestones.map((m, i) => (
                <div key={m.id ?? `new-${i}`} style={{ display: 'grid', gridTemplateColumns: '2fr 1fr 1fr auto', gap: 8, marginBottom: 6, alignItems: 'center' }}>
                  <input className="input" aria-label={`Key date ${i + 1} name`} required maxLength={200} value={m.title} onChange={(e) => patchMilestone(i, { title: e.target.value })} />
                  <input className="input" type="date" aria-label={`Key date ${i + 1} due`} required value={m.dueDate} onChange={(e) => patchMilestone(i, { dueDate: e.target.value })} />
                  <input className="input" type="date" aria-label={`Key date ${i + 1} done on`} value={m.doneOn} onChange={(e) => patchMilestone(i, { doneOn: e.target.value })} />
                  <button type="button" className="btn-icon" aria-label={`Remove key date ${i + 1}`} title="Remove"
                    onClick={() => patch({ milestones: draft.milestones.filter((_, j) => j !== i) })}>
                    <X size={14} />
                  </button>
                </div>
              ))}
              {draft.milestones.length < 30 && (
                <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }}
                  onClick={() => patch({ milestones: [...draft.milestones, { title: '', dueDate: '', doneOn: '' }] })}>
                  Add key date
                </button>
              )}
            </fieldset>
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
        {data?.audits.length === 0 && <span style={{ color: 'var(--muted)' }}>No vendor audits recorded.</span>}
        {data && data.audits.length > 0 && (
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th scope="col">Audit</th>
                  <th scope="col">Status</th>
                  <th scope="col">Key dates</th>
                  {data.canSeeMoney && <th scope="col">Exposure / settled</th>}
                  <th scope="col">
                    <span className="sr-only">Actions</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.audits.map((a) => (
                  <tr key={a.id}>
                    <td>
                      <strong>{a.publisher}</strong>
                      <div style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                        {[a.auditor, a.noticeDate && `notice ${formatDate(a.noticeDate)}`].filter(Boolean).join(' · ')}
                        {a.scope && <div style={{ whiteSpace: 'pre-wrap' }}>{a.scope}</div>}
                      </div>
                    </td>
                    <td>{AUDIT_STATUSES[a.status]}</td>
                    <td>
                      <ul style={{ margin: 0, paddingLeft: 16, fontSize: 12.5 }}>
                        {a.milestones.map((m) => (
                          <li key={m.id} style={m.overdue ? { color: 'var(--red-fg)' } : undefined}>
                            {m.title}: {m.doneOn ? `done ${formatDate(m.doneOn)}` : `due ${formatDate(m.dueDate)}${m.overdue ? ' (overdue)' : ''}`}
                          </li>
                        ))}
                      </ul>
                    </td>
                    {data.canSeeMoney && (
                      <td>
                        {a.exposureValue == null ? '—' : pounds(a.exposureValue)} / {a.settledValue == null ? '—' : pounds(a.settledValue)}
                      </td>
                    )}
                    <td style={{ whiteSpace: 'nowrap' }}>
                      {canWrite && (
                        <button type="button" className="btn-icon" aria-label={`Edit the ${a.publisher} audit`} title="Edit" onClick={() => setDraft(toDraft(a))}>
                          <Pencil size={14} />
                        </button>
                      )}
                      {can('accounts:delete') && (
                        <button type="button" className="btn-icon" aria-label={`Delete the ${a.publisher} audit`} title="Delete" onClick={() => void remove(a)}>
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

/** Every open vendor audit, soonest key date first, for the Reporting page. Shows nothing when there are none or the API can't be reached. */
export const VendorAuditsPortfolioCard: React.FC = () => {
  const { role } = useRole();
  const [rows, setRows] = useState<{ accountName: string; audit: VendorAudit }[] | null>(null);
  useEffect(() => {
    let live = true;
    apiJson<{ accountName: string; audit: VendorAudit }[]>('/vendor-audits', role)
      .then((r) => live && setRows(Array.isArray(r) ? r : null))
      .catch(() => live && setRows(null)); // the rest of the page still works
    return () => {
      live = false;
    };
  }, [role]);
  if (!rows || rows.length === 0) return null;
  const seeMoney = rows.some((r) => r.audit.exposureValue != null || r.audit.settledValue != null);
  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h3>Open vendor audits ({rows.length})</h3>
      </div>
      <div className="card-body">
        <div className="table-wrap">
          <table className="data-table">
            <thead>
              <tr>
                <th scope="col">Customer</th>
                <th scope="col">Publisher</th>
                <th scope="col">Status</th>
                <th scope="col">Key dates</th>
                {seeMoney && <th scope="col">Exposure</th>}
              </tr>
            </thead>
            <tbody>
              {rows.map(({ accountName, audit: a }) => (
                <tr key={a.id}>
                  <td>
                    <Link to={`/accounts/${a.accountId}?tab=plan`} className="table-link">
                      {accountName}
                    </Link>
                  </td>
                  <td>{a.publisher}</td>
                  <td>{AUDIT_STATUSES[a.status]}</td>
                  <td style={a.overdue > 0 ? { color: 'var(--red-fg)' } : undefined}>{nextDueText(a)}</td>
                  {seeMoney && <td>{a.exposureValue == null ? '—' : pounds(a.exposureValue)}</td>}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
