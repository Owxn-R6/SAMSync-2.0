import React, { useCallback, useEffect, useState } from 'react';
import { Pencil, Trash2 } from 'lucide-react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { isoDay } from '../data/activities';
import { selectOptions } from '../data/accountFieldOptions';
import { useOptionLists } from '../data/optionLists';
import { useMe } from '../data/mine';
import { personOptions } from '../data/people';
import { PersonPicker } from './PersonPicker';
import { AccountActivity } from '../types';
import { Combobox } from './Combobox';
import { orbitAccountUrl, useOrbitSite } from './orbitLink';
import { confirmDialog } from './confirmDialog';
import { formatDate } from '../utils/localDate';

type Draft = Omit<AccountActivity, 'id' | 'accountId' | 'authorName' | 'canEdit'> & { id?: string };

const FIELDS: { key: 'attendees' | 'summary' | 'outcome'; label: string; required?: boolean }[] = [
  { key: 'attendees', label: 'Attendees (names, contacts and staff)' },
  { key: 'summary', label: 'Summary', required: true },
  { key: 'outcome', label: 'Outcome' },
];

interface Props {
  accountId: string;
  canWrite: boolean;
  /** Issue #663: what a new activity is logged from. */
  link?: Pick<AccountActivity, 'caseId' | 'consultancyProjectId'>;
  /** Given: just the form for a new activity (LogActivityDialog), and this is called on save or cancel. */
  onDone?: () => void;
}

/** Issue #173: log and list the calls, meetings and other contact with one account. */
export const ActivitiesCard: React.FC<Props> = ({ accountId, canWrite, link, onDone }) => {
  const { role } = useRole();
  const { users, contacts, cases, projects } = useSamSyncData();
  const accountContacts = contacts.filter((c) => c.accountId === accountId);
  const contactName = (id: string) => contacts.find((c) => c.id === id)?.fullName;
  const me = useMe();
  const types = useOptionLists().ActivityType;
  const inOrbit = orbitAccountUrl(useOrbitSite(), accountId);
  const { showToast } = useToast();
  const [activities, setActivities] = useState<AccountActivity[]>([]);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [error, setError] = useState('');
  const [saving, setSaving] = useState(false);

  const load = useCallback(
    () =>
      apiJson<AccountActivity[]>(`/activities?accountId=${encodeURIComponent(accountId)}`, role)
        .then((rows) => {
          setActivities(rows);
          setError('');
        })
        .catch(() => setError("Couldn't load activities.")),
    [accountId, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    if (!onDone) void load();
  }, [load, reconnects, onDone]);

  const patch = (p: Partial<Draft>) => setDraft((d) => (d ? { ...d, ...p } : d));

  const newDraft = (): Draft => ({
    type: types[0] ?? '',
    date: isoDay(new Date()),
    attendees: '',
    summary: '',
    outcome: '',
    followUpDate: '',
    // Whoever logs it owns the follow-up, when they can be given work
    followUpOwnerUserId: personOptions(users, 'followUps').find((o) => o.value === me.id || (!me.id && o.label === me.name))?.value ?? '',
    followUpDone: false,
    contactIds: [],
    ...link,
  });

  const startNew = () => {
    setError('');
    setDraft(newDraft());
  };

  const close = () => (onDone ? onDone() : setDraft(null));
  // The dialog's form is there from the start
  if (onDone && !draft) setDraft(newDraft());

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft || saving) return;
    setSaving(true);
    try {
      await apiJson(draft.id ? `/activities/${draft.id}` : '/activities', role, {
        method: draft.id ? 'PUT' : 'POST',
        body: { ...draft, id: draft.id ?? '', accountId, followUpDate: draft.followUpDate || null },
      });
      showToast('Activity saved');
      close();
      if (!onDone) await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to save the activity.');
    } finally {
      setSaving(false);
    }
  };

  const remove = async (id: string) => {
    if (!(await confirmDialog({ title: 'Delete activity?', message: "This activity will be deleted. This can't be undone.", confirmLabel: 'Delete', danger: true }))) return;
    try {
      await apiJson<void>(`/activities/${id}`, role, { method: 'DELETE' });
      showToast('Activity deleted', 'info');
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to delete the activity.');
    }
  };

  const alert = error && (
    <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
      {error}
    </div>
  );
  const form = draft && (
          <form onSubmit={save} style={{ marginBottom: 14 }}>
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="act-type">Type</label>
                <Combobox id="act-type" className="select" value={draft.type} onChange={(e) => patch({ type: e.target.value })}>
                  {selectOptions(types, draft.type).map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.label}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="act-date">Date</label>
                <input id="act-date" type="date" className="input" required max={isoDay(new Date(), 1)} value={draft.date} onChange={(e) => patch({ date: e.target.value })} />
              </div>
              {accountContacts.length > 0 && (
                <fieldset className="form-group full" style={{ border: 0, padding: 0, margin: 0 }}>
                  <legend>Spoke to (sets each contact's last spoke to)</legend>
                  <div style={{ display: 'flex', flexWrap: 'wrap', gap: '4px 14px' }}>
                    {accountContacts.map((c) => (
                      <label key={c.id} style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                        <input
                          type="checkbox"
                          checked={draft.contactIds.includes(c.id)}
                          onChange={(e) =>
                            patch({ contactIds: e.target.checked ? [...draft.contactIds, c.id] : draft.contactIds.filter((x) => x !== c.id) })
                          }
                        />
                        {c.fullName}
                      </label>
                    ))}
                  </div>
                </fieldset>
              )}
              {FIELDS.map((f) => (
                <div key={f.key} className="form-group full">
                  <label htmlFor={`act-${f.key}`}>{f.label}</label>
                  <textarea
                    id={`act-${f.key}`}
                    className="textarea"
                    rows={f.key === 'summary' ? 3 : 1}
                    maxLength={2000}
                    required={f.required}
                    value={draft[f.key]}
                    onChange={(e) => patch({ [f.key]: e.target.value })}
                  />
                </div>
              ))}
              <div className="form-group">
                <label htmlFor="act-followup">Follow-up date (optional)</label>
                <input id="act-followup" type="date" className="input" value={draft.followUpDate ?? ''} onChange={(e) => patch({ followUpDate: e.target.value })} />
              </div>
              <div className="form-group">
                <label htmlFor="act-owner">Follow-up owner</label>
                <PersonPicker kind="followUps" id="act-owner" emptyLabel="Nobody" userId={draft.followUpOwnerUserId} name={draft.followUpOwner}
                  onChange={(followUpOwnerUserId, followUpOwner) => patch({ followUpOwnerUserId, followUpOwner })} />
              </div>
              {draft.id && draft.followUpDate && (
                <div className="form-group full">
                  <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                    <input type="checkbox" checked={draft.followUpDone} onChange={(e) => patch({ followUpDone: e.target.checked })} />
                    Follow-up done
                  </label>
                </div>
              )}
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
              <button type="button" className="btn" onClick={close}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={saving}>
                {saving ? 'Saving...' : 'Save activity'}
              </button>
            </div>
          </form>
  );

  if (onDone) {
    return (
      <>
        {alert}
        {form}
      </>
    );
  }

  return (
    <div className="card">
      <div className="card-header">
        <h3>Activities ({activities.length})</h3>
        {canWrite && !draft && (
          <button type="button" className="btn" style={{ padding: '4px 9px', fontSize: 12 }} onClick={startNew}>
            Log activity
          </button>
        )}
      </div>
      <div className="card-body">
        {alert}
        {form}
        {activities.length === 0 && !error && <span style={{ color: 'var(--muted)' }}>No activities logged yet.</span>}
        <div style={{ display: 'grid', gap: 10, maxHeight: 420, overflowY: 'auto' }}>
          {activities.map((a) => (
            <div key={a.id} style={{ background: 'var(--surface-alt)', border: '1px solid var(--border)', borderRadius: 8, padding: '10px 12px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                <div>
                  <span className="badge badge-blue">{a.type}</span> <span className="mono-id">{formatDate(a.date)}</span>{' '}
                  <span style={{ fontSize: 12, color: 'var(--muted)' }}>{a.authorName}</span>
                </div>
                {canWrite && a.canEdit && (
                  <div style={{ display: 'flex' }}>
                    <button type="button" className="btn-icon" aria-label={`Edit ${a.type} on ${formatDate(a.date)}`} title="Edit" onClick={() => setDraft({ ...a, contactIds: a.contactIds ?? [] })}>
                      <Pencil size={14} />
                    </button>
                    {role !== 'CJT' && (
                      <button type="button" className="btn-icon" aria-label={`Delete ${a.type} on ${formatDate(a.date)}`} title="Delete" onClick={() => void remove(a.id)}>
                        <Trash2 size={14} />
                      </button>
                    )}
                  </div>
                )}
              </div>
              <div style={{ whiteSpace: 'pre-wrap', fontSize: 13.5, marginTop: 6 }}>{a.summary}</div>
              <div style={{ fontSize: 12.5, color: 'var(--muted)', whiteSpace: 'pre-wrap' }}>
                {a.contactIds?.length ? <div>Spoke to: {a.contactIds.map(contactName).filter(Boolean).join(', ')}</div> : null}
                {a.attendees && <div>Attendees: {a.attendees}</div>}
                {a.outcome && <div>Outcome: {a.outcome}</div>}
                {a.caseId && (
                  <div>
                    <Link to={`/cases/${a.caseId}`}>Case {cases.find((c) => c.id === a.caseId)?.caseNumber}</Link>
                  </div>
                )}
                {a.consultancyProjectId && (
                  <div>
                    <Link to={`/consultancy/${a.consultancyProjectId}`}>Project {projects.find((p) => p.id === a.consultancyProjectId)?.projectName}</Link>
                  </div>
                )}
                {a.sourceApp === 'orbit' && inOrbit && (
                  <div>
                    <a href={inOrbit} target="_blank" rel="noopener noreferrer">
                      Open in ORBIT
                    </a>
                  </div>
                )}
                {a.followUpDate && (
                  <div>
                    Follow-up {formatDate(a.followUpDate)}
                    {a.followUpOwner ? ` (${a.followUpOwner})` : ''}
                    {a.followUpDone ? ' - done' : ''}
                  </div>
                )}
              </div>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
};
