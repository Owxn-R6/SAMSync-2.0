import React, { useCallback, useEffect, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { Pencil, Trash2 } from 'lucide-react';
import { apiJson, getBlob } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { AccountPlan, AccountPlanItem, PLAN_KINDS, PlanKind, QBR_CADENCES, cadenceLabel } from '../data/accountPlans';
import { defaultCjt, NOBODY_FOR_CJT, personOptions } from '../data/people';
import { formatDate, localDate } from '../utils/localDate';
import { Combobox } from './Combobox';
import { PersonPicker } from './PersonPicker';
import { confirmDialog } from './confirmDialog';

type Draft = { id?: string; kind: PlanKind; title: string; notes: string; ownerUserId: string; ownerName: string; reviewDate: string; consultancyProjectId?: string | null };

const blank = (kind: PlanKind = 'Goal'): Draft => ({ kind, title: '', notes: '', ownerUserId: '', ownerName: '', reviewDate: '' });

const itemBody = (d: Draft) => ({
  kind: d.kind,
  title: d.title,
  notes: d.notes,
  ownerUserId: d.ownerUserId || null,
  reviewDate: d.reviewDate || null,
  consultancyProjectId: d.consultancyProjectId ?? null,
});

/**
 * Issue #179: the account plan (goals, objectives, risks, opportunities and key stakeholders, each with an owner and review
 * date) and the QBR cadence. The last QBR comes from the activity log or ORBIT's review packs; it is never typed in.
 */
export const AccountPlanCard: React.FC<{ accountId: string; accountName: string }> = ({ accountId, accountName }) => {
  const { role, can, currentUserName, user } = useRole();
  const { users, addProject } = useSamSyncData();
  // The opportunity being turned into a project: it needs a CJT first
  const [making, setMaking] = useState<{ itemId: string; cjtUserId: string }>();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const canWrite = can('accounts:write');
  const [plan, setPlan] = useState<AccountPlan | null>(null);
  const [cadence, setCadence] = useState('');
  const [qbrOwner, setQbrOwner] = useState('');
  const [draft, setDraft] = useState<Draft | null>(null);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const show = (p: AccountPlan) => {
    setPlan(p);
    setCadence(p.qbrCadenceMonths ? String(p.qbrCadenceMonths) : '');
    setQbrOwner(p.qbrOwnerUserId ?? '');
    setError('');
  };
  const load = useCallback(
    () =>
      apiJson<AccountPlan>(`/account-plans/${encodeURIComponent(accountId)}`, role)
        .then(show)
        .catch(() => setError("Couldn't load the account plan.")),
    [accountId, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const run = async (work: () => Promise<AccountPlan | void>, done: string, failed: string) => {
    if (saving) return;
    setSaving(true);
    try {
      const result = await work();
      if (result) show(result);
      else await load();
      showToast(done);
      return true;
    } catch (err) {
      setError(err instanceof Error ? err.message : failed);
      return false;
    } finally {
      setSaving(false);
    }
  };

  const saveQbr = () =>
    run(
      () =>
        apiJson<AccountPlan>(`/account-plans/${accountId}`, role, {
          method: 'PUT',
          body: { qbrCadenceMonths: cadence ? Number(cadence) : null, qbrOwnerUserId: qbrOwner || null },
        }),
      'QBR cadence saved',
      "The QBR cadence wasn't saved."
    );

  const saveItem = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft) return;
    const ok = await run(
      () =>
        apiJson<AccountPlan>(draft.id ? `/account-plans/${accountId}/items/${draft.id}` : `/account-plans/${accountId}/items`, role, {
          method: draft.id ? 'PUT' : 'POST',
          body: itemBody(draft),
        }),
      'Plan saved',
      "The plan item wasn't saved."
    );
    if (ok) setDraft(null);
  };

  const remove = async (item: AccountPlanItem) => {
    if (!(await confirmDialog({ title: 'Delete plan item?', message: `"${item.title}" will be deleted from the plan. This can't be undone.`, confirmLabel: 'Delete', danger: true }))) return;
    void run(() => apiJson<void>(`/account-plans/${accountId}/items/${item.id}`, role, { method: 'DELETE' }), 'Removed from the plan', "It wasn't removed.");
  };

  // The project is made first, then linked, so a failed link still leaves the project to find on the Consultancy page
  const makeProject = async (item: AccountPlanItem, cjtUserId: string) => {
    if (saving || !cjtUserId) return;
    setSaving(true);
    try {
      const created = await addProject({
        id: crypto.randomUUID(),
        projectName: item.title,
        accountId,
        accountName,
        consultant: currentUserName.replace(/\s*\([^)]*\)$/, ''),
        cjtUserId,
        cjt: users.find((u) => u.id === cjtUserId)?.fullName ?? '',
        status: 'New',
        workType: 'Scoping',
        estimatedHours: 0,
        chargeable: true,
        invoiced: false,
        revenue: 0,
        grossProfit: 0,
        orderReference: '',
        purchaseOrderReference: '',
        statementOfWorkName: '',
        bookedDate: localDate(),
        description: item.notes,
      });
      await apiJson(`/account-plans/${accountId}/items/${item.id}`, role, {
        method: 'PUT',
        body: itemBody({ ...toDraft(item), consultancyProjectId: created.id }),
      });
      showToast(`Created project "${created.projectName}"`);
      navigate(`/consultancy/${created.id}`);
    } catch (err) {
      setError(err instanceof Error ? err.message : "The project wasn't created.");
      setSaving(false);
    }
  };

  // Issue #554: made fresh for whoever downloads it, so money shows only to finance roles
  const downloadPack = async () => {
    if (saving) return;
    setSaving(true);
    try {
      const { blob, filename } = await getBlob(`/account-plans/${encodeURIComponent(accountId)}/qbr-pack`, role);
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = filename || `QBR pack ${accountName}.pdf`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
    } catch (err) {
      setError(err instanceof Error ? err.message : "The QBR pack wasn't made.");
    } finally {
      setSaving(false);
    }
  };

  const qbrChanged = plan !== null && (cadence !== (plan.qbrCadenceMonths ? String(plan.qbrCadenceMonths) : '') || qbrOwner !== (plan.qbrOwnerUserId ?? ''));
  const patch = (p: Partial<Draft>) => setDraft((d) => (d ? { ...d, ...p } : d));

  return (
    <div style={{ display: 'grid', gap: 16 }}>
      {error && (
        <div className="alert-error" role="alert">
          {error}
        </div>
      )}
      <div className="card">
        <div className="card-header">
          <h3>QBRs</h3>
          <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }} disabled={saving} onClick={() => void downloadPack()}>
            QBR pack (PDF)
          </button>
        </div>
        <div className="card-body">
          {plan && (
            <>
              <div className="form-grid">
                <div className="form-group">
                  <label htmlFor="qbr-cadence">Cadence</label>
                  <Combobox id="qbr-cadence" className="select" disabled={!canWrite} value={cadence} onChange={(e) => setCadence(e.target.value)}>
                    <option value="">Not tracked</option>
                    {QBR_CADENCES.map((c) => (
                      <option key={c.months} value={String(c.months)}>
                        {c.label}
                      </option>
                    ))}
                  </Combobox>
                </div>
                <div className="form-group">
                  <label htmlFor="qbr-owner">QBR owner</label>
                  <PersonPicker kind="accountPlans" id="qbr-owner" emptyLabel="Nobody" disabled={!canWrite} userId={qbrOwner} name={plan.qbrOwnerName}
                    onChange={(id) => setQbrOwner(id)} />
                </div>
              </div>
              <p style={{ margin: '4px 0 0', fontSize: 13.5 }}>
                Last QBR: <span className="mono-id">{plan.lastQbr ? formatDate(plan.lastQbr) : 'none logged'}</span> &bull; Next due:{' '}
                {plan.nextQbrDue ? (
                  <span className="status-inline">
                    <span className={`status-dot ${plan.qbrOverdue ? 'dot-red' : 'dot-green'}`} aria-hidden="true" />
                    <span className="mono-id">{formatDate(plan.nextQbrDue)}</span>
                    {plan.qbrOverdue && <span className="badge badge-red">Overdue</span>}
                  </span>
                ) : (
                  cadenceLabel(plan.qbrCadenceMonths)
                )}
              </p>
              <p style={{ margin: '4px 0 0', fontSize: 12.5, color: 'var(--muted)' }}>
                Log a QBR in Activities, or save a review pack in ORBIT, and the next one is worked out from it. The calendar plans
                QBRs this often too. Not tracked: it goes by the service they bought.
              </p>
              {canWrite && qbrChanged && (
                <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 8 }}>
                  <button type="button" className="btn btn-primary" disabled={saving} onClick={() => void saveQbr()}>
                    Save QBR cadence
                  </button>
                </div>
              )}
            </>
          )}
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>Account plan ({plan?.items.length ?? 0})</h3>
          {canWrite && !draft && (
            <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }} onClick={() => setDraft(blank())}>
              Add to plan
            </button>
          )}
        </div>
        <div className="card-body">
          {draft && (
            <form onSubmit={saveItem} style={{ marginBottom: 14 }}>
              <div className="form-grid">
                <div className="form-group">
                  <label htmlFor="plan-kind">Type</label>
                  <Combobox id="plan-kind" className="select" value={draft.kind} onChange={(e) => patch({ kind: e.target.value as PlanKind })}>
                    {PLAN_KINDS.map((k) => (
                      <option key={k} value={k}>
                        {k}
                      </option>
                    ))}
                  </Combobox>
                </div>
                <div className="form-group">
                  <label htmlFor="plan-title">Title</label>
                  <input id="plan-title" className="input" required maxLength={200} value={draft.title} onChange={(e) => patch({ title: e.target.value })} />
                </div>
                <div className="form-group full">
                  <label htmlFor="plan-notes">Notes</label>
                  <textarea id="plan-notes" className="textarea" rows={2} maxLength={4000} value={draft.notes} onChange={(e) => patch({ notes: e.target.value })} />
                </div>
                <div className="form-group">
                  <label htmlFor="plan-owner">Owner</label>
                  <PersonPicker kind="accountPlans" id="plan-owner" emptyLabel="Nobody" userId={draft.ownerUserId} name={draft.ownerName}
                    onChange={(ownerUserId, ownerName) => patch({ ownerUserId, ownerName })} />
                </div>
                <div className="form-group">
                  <label htmlFor="plan-review">Review date</label>
                  <input id="plan-review" type="date" className="input" value={draft.reviewDate} onChange={(e) => patch({ reviewDate: e.target.value })} />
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
          {plan?.items.length === 0 && <span style={{ color: 'var(--muted)' }}>Nothing in the plan yet.</span>}
          <div style={{ display: 'grid', gap: 10 }}>
            {plan?.items.map((i) => (
              <div key={i.id} style={{ background: 'var(--surface-alt)', border: '1px solid var(--border)', borderRadius: 8, padding: '10px 12px' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                  <div>
                    <span className="badge badge-blue">{i.kind}</span> <strong>{i.title}</strong>
                  </div>
                  <div style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
                    {i.kind === 'Opportunity' && !i.consultancyProjectId && can('consultancy:write') && canWrite && (
                      <button type="button" className="btn" style={{ padding: '3px 8px', fontSize: 12 }} disabled={saving} onClick={() => setMaking({ itemId: i.id, cjtUserId: defaultCjt(users, user?.id) })}>
                        Make consultancy project
                      </button>
                    )}
                    {canWrite && (
                      <button type="button" className="btn-icon" aria-label={`Edit ${i.title}`} title="Edit" onClick={() => setDraft(toDraft(i))}>
                        <Pencil size={14} />
                      </button>
                    )}
                    {can('accounts:delete') && (
                      <button type="button" className="btn-icon" aria-label={`Delete ${i.title}`} title="Delete" onClick={() => remove(i)}>
                        <Trash2 size={14} />
                      </button>
                    )}
                  </div>
                </div>
                {making?.itemId === i.id && !i.consultancyProjectId && (
                  <form
                    style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 8, marginTop: 8 }}
                    onSubmit={(e) => {
                      e.preventDefault();
                      void makeProject(i, making.cjtUserId);
                    }}
                  >
                    <label htmlFor="plan-cjt">CJT *</label>
                    <PersonPicker kind="projectCjt" id="plan-cjt" required emptyLabel="Needs a CJT"
                      userId={making.cjtUserId}
                      onChange={(cjtUserId) => setMaking({ itemId: i.id, cjtUserId })}
                    />
                    <button type="submit" className="btn btn-primary" disabled={saving || !making.cjtUserId}>Create project</button>
                    <button type="button" className="btn" onClick={() => setMaking(undefined)}>Cancel</button>
                    {personOptions(users, 'projectCjt').length === 0 && <span>{NOBODY_FOR_CJT}</span>}
                  </form>
                )}
                {i.notes && <div style={{ whiteSpace: 'pre-wrap', fontSize: 13.5, marginTop: 6 }}>{i.notes}</div>}
                <div style={{ fontSize: 12.5, color: 'var(--muted)', marginTop: 4 }}>
                  Owner: {i.ownerName ?? 'nobody'}
                  {i.reviewDate && (
                    <>
                      {' '}
                      &bull; Review {formatDate(i.reviewDate)} {i.reviewOverdue && <span className="badge badge-red">Overdue</span>}
                    </>
                  )}
                  {i.consultancyProjectId && (
                    <>
                      {' '}
                      &bull; Project: <Link to={`/consultancy/${i.consultancyProjectId}`}>{i.consultancyProjectName ?? 'open'}</Link>
                    </>
                  )}
                </div>
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
};

const toDraft = (i: AccountPlanItem): Draft => ({
  id: i.id,
  kind: i.kind,
  title: i.title,
  notes: i.notes,
  ownerUserId: i.ownerUserId ?? '',
  ownerName: i.ownerName ?? '',
  reviewDate: i.reviewDate ?? '',
  consultancyProjectId: i.consultancyProjectId,
});
