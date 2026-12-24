import React, { useCallback, useEffect, useState } from 'react';
import { Pencil, Trash2 } from 'lucide-react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { ACTIVITY_TYPES, isoDay } from '../data/activities';
import { AccountActivity } from '../types';
import { Combobox } from './Combobox';
import { PersonPicker } from './PersonPicker';
import { useSamSyncData } from '../context/SamSyncDataContext';

type Draft = Omit<AccountActivity, 'id' | 'accountId' | 'authorName' | 'canEdit'> & { id?: string };

const FIELDS: { key: 'attendees' | 'summary' | 'outcome'; label: string; required?: boolean }[] = [
  { key: 'attendees', label: 'Attendees (names, contacts and staff)' },
  { key: 'summary', label: 'Summary', required: true },
  { key: 'outcome', label: 'Outcome' },
];

/** Issue #173: log and list the calls, meetings and other contact with one account. */
export const ActivitiesCard: React.FC<{ accountId: string; canWrite: boolean }> = ({ accountId, canWrite }) => {
  const { role, user } = useRole();
  const { users } = useSamSyncData();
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
    void load();
  }, [load, reconnects]);

  const patch = (p: Partial<Draft>) => setDraft((d) => (d ? { ...d, ...p } : d));

  const startNew = () => {
    setError('');
    setDraft({
      type: ACTIVITY_TYPES[0],
      date: isoDay(new Date()),
      attendees: '',
      summary: '',
      outcome: '',
      followUpDate: '',
      // Issue #486: whoever logs it, if they can be assigned to
      followUpOwnerUserId: users.some((u) => u.id === user?.id && u.isActive && u.isAssignable !== false) ? user!.id : '',
      followUpOwner: '',
      followUpDone: false,
    });
  };

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft || saving) return;
    setSaving(true);
    try {
      await apiJson(draft.id ? `/activities/${draft.id}` : '/activities', role, {
        method: draft.id ? 'PUT' : 'POST',
        body: { ...draft, id: draft.id ?? '', accountId, followUpDate: draft.followUpDate || null },
      });
      setDraft(null);
      showToast('Activity saved');
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to save the activity.');
    } finally {
      setSaving(false);
    }
  };

  const remove = async (id: string) => {
    if (!window.confirm('Delete this activity?')) return;
    try {
      await apiJson<void>(`/activities/${id}`, role, { method: 'DELETE' });
      showToast('Activity deleted', 'info');
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to delete the activity.');
    }
  };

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
        {error && (
          <div className="alert-error" role="alert" style={{ marginBottom: 10 }}>
            {error}
          </div>
        )}
        {draft && (
          <form onSubmit={save} style={{ marginBottom: 14 }}>
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="act-type">Type</label>
                <Combobox id="act-type" className="select" value={draft.type} onChange={(e) => patch({ type: e.target.value })}>
                  {ACTIVITY_TYPES.map((t) => (
                    <option key={t}>{t}</option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="act-date">Date</label>
                <input id="act-date" type="date" className="input" required max={isoDay(new Date(), 1)} value={draft.date} onChange={(e) => patch({ date: e.target.value })} />
              </div>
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
                <PersonPicker
                  id="act-owner"
                  className="input"
                  users={users}
                  emptyLabel="Nobody"
                  userId={draft.followUpOwnerUserId}
                  name={draft.followUpOwner}
                  onChange={(id, name) => patch({ followUpOwnerUserId: id, followUpOwner: name })}
                />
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
              <button type="button" className="btn" onClick={() => setDraft(null)}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={saving}>
                {saving ? 'Saving...' : 'Save activity'}
              </button>
            </div>
          </form>
        )}
        {activities.length === 0 && !error && <span style={{ color: 'var(--muted)' }}>No activities logged yet.</span>}
        <div style={{ display: 'grid', gap: 10, maxHeight: 420, overflowY: 'auto' }}>
          {activities.map((a) => (
            <div key={a.id} style={{ background: 'var(--surface-alt)', border: '1px solid var(--border)', borderRadius: 8, padding: '10px 12px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                <div>
                  <span className="badge badge-blue">{a.type}</span> <span className="mono-id">{a.date}</span>{' '}
                  <span style={{ fontSize: 12, color: 'var(--muted)' }}>{a.authorName}</span>
                </div>
                {canWrite && a.canEdit && (
                  <div style={{ display: 'flex' }}>
                    <button type="button" className="btn-icon" aria-label={`Edit ${a.type} on ${a.date}`} title="Edit" onClick={() => setDraft({ ...a })}>
                      <Pencil size={14} />
                    </button>
                    {role !== 'CJT' && (
                      <button type="button" className="btn-icon" aria-label={`Delete ${a.type} on ${a.date}`} title="Delete" onClick={() => void remove(a.id)}>
                        <Trash2 size={14} />
                      </button>
                    )}
                  </div>
                )}
              </div>
              <div style={{ whiteSpace: 'pre-wrap', fontSize: 13.5, marginTop: 6 }}>{a.summary}</div>
              <div style={{ fontSize: 12.5, color: 'var(--muted)', whiteSpace: 'pre-wrap' }}>
                {a.attendees && <div>Attendees: {a.attendees}</div>}
                {a.outcome && <div>Outcome: {a.outcome}</div>}
                {a.followUpDate && (
                  <div>
                    Follow-up {a.followUpDate}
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
