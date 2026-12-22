import React, { useEffect, useState } from 'react';
import { Plus, Trash2, X } from 'lucide-react';
import { apiJson } from '../api/client';
import { PEOPLE_LISTS, PeopleListKey } from '../data/accountFieldOptions';
import { RoleName } from '../types';

interface ListItem {
  id: string;
  name: string;
}

interface Props {
  role: RoleName;
  onClose: () => void;
  /** Called after a name is added or removed, so the account screen can reload its dropdowns. */
  onChanged: () => void;
}

/**
 * Lets Admins and Leads add and remove names on the account people lists: Intelligence Analyst
 * (SAM Support, Analyst Aligned, L3 Escalation) and ITXM Specialist, as in SAMSync 1.x.
 */
export const PeopleListsDialog: React.FC<Props> = ({ role, onClose, onChanged }) => {
  const [lists, setLists] = useState<Record<PeopleListKey, ListItem[]>>({
    'intelligence-analysts': [],
    'itxm-specialists': [],
  });
  const [drafts, setDrafts] = useState<Record<PeopleListKey, string>>({
    'intelligence-analysts': '',
    'itxm-specialists': '',
  });
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const [version, setVersion] = useState(0);

  useEffect(() => {
    let cancelled = false;
    Promise.all(PEOPLE_LISTS.map((l) => apiJson<ListItem[]>(`/account-field-lists/${l.key}`, role)))
      .then(([analysts, itxm]) => {
        if (!cancelled) setLists({ 'intelligence-analysts': analysts, 'itxm-specialists': itxm });
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load the lists.');
      });
    return () => {
      cancelled = true;
    };
  }, [role, version]);

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError('');
    try {
      await action();
      setVersion((v) => v + 1);
      onChanged();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'That change could not be saved.');
    } finally {
      setBusy(false);
    }
  };

  const add = (key: PeopleListKey) => (e: React.FormEvent) => {
    e.preventDefault();
    const name = drafts[key].trim();
    if (!name) return;
    void run(async () => {
      await apiJson(`/account-field-lists/${key}`, role, { method: 'POST', body: { name } });
      setDrafts((d) => ({ ...d, [key]: '' }));
    });
  };

  const remove = (key: PeopleListKey, item: ListItem) =>
    run(() => apiJson(`/account-field-lists/${key}/${encodeURIComponent(item.id)}`, role, { method: 'DELETE' }));

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div className="modal" role="dialog" aria-label="Manage people lists" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h3>Manage people lists</h3>
          <button className="btn-icon" onClick={onClose} aria-label="Close">
            <X size={18} />
          </button>
        </div>
        <div className="modal-body" style={{ display: 'flex', flexDirection: 'column', gap: 18 }}>
          <p className="page-desc" style={{ margin: 0 }}>
            Removing a name takes it off the dropdowns. Accounts that already use it keep it until they are changed.
          </p>
          {error && <div style={{ color: 'var(--red-fg)', fontSize: 13 }}>{error}</div>}
          {PEOPLE_LISTS.map((l) => (
            <section key={l.key}>
              <h4 style={{ margin: '0 0 4px' }}>{l.title}</h4>
              <div className="page-desc" style={{ marginBottom: 8 }}>
                Used for {l.usedFor}
              </div>
              {lists[l.key].length === 0 ? (
                <div className="page-desc">No names yet.</div>
              ) : (
                <ul style={{ listStyle: 'none', margin: 0, padding: 0 }}>
                  {lists[l.key].map((item) => (
                    <li
                      key={item.id}
                      style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', padding: '4px 0' }}
                    >
                      <span>{item.name}</span>
                      <button
                        className="btn-icon"
                        disabled={busy}
                        onClick={() => void remove(l.key, item)}
                        aria-label={`Remove ${item.name} from ${l.title}`}
                      >
                        <Trash2 size={15} />
                      </button>
                    </li>
                  ))}
                </ul>
              )}
              <form onSubmit={add(l.key)} style={{ display: 'flex', gap: 8, marginTop: 8 }}>
                <input
                  className="input"
                  aria-label={`New name for ${l.title}`}
                  placeholder="Full name"
                  maxLength={120}
                  value={drafts[l.key]}
                  onChange={(e) => setDrafts((d) => ({ ...d, [l.key]: e.target.value }))}
                />
                <button type="submit" className="btn" disabled={busy || !drafts[l.key].trim()}>
                  <Plus size={14} /> Add
                </button>
              </form>
            </section>
          ))}
        </div>
      </div>
    </div>
  );
};
