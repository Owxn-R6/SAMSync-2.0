import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';

interface ListValue {
  id: string;
  name: string;
  isActive: boolean;
}

interface OptionList {
  category: string;
  label: string;
  values: ListValue[];
}

/**
 * Issue #488: add, rename, retire and order the values of Sync's dropdown lists. A rename changes the records that
 * hold the old value; a retired value stays on its records but isn't offered for new ones.
 */
export const OptionListsCard: React.FC = () => {
  const [lists, setLists] = useState<OptionList[] | null>(null);
  const [names, setNames] = useState<Record<string, string>>({});
  const [adding, setAdding] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');

  const load = () =>
    adminApi
      .get<OptionList[]>('/api/option-lists')
      .then((l) => {
        setLists(l);
        setNames(Object.fromEntries(l.flatMap((list) => list.values.map((v) => [v.id, v.name]))));
      })
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const run = async (work: () => Promise<string | void>) => {
    setBusy(true);
    setError('');
    setNotice('');
    try {
      const said = await work();
      if (said) setNotice(said);
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const add = (list: OptionList) =>
    run(async () => {
      await adminApi.post(`/api/option-lists/${list.category}`, { name: adding[list.category] ?? '' });
      setAdding({ ...adding, [list.category]: '' });
    });

  const change = (list: OptionList, v: ListValue, body: { name?: string; isActive?: boolean }) =>
    run(async () => {
      const res = await adminApi.put<{ records: number }>(`/api/option-lists/${list.category}/${v.id}`, body);
      if (body.name !== undefined) return `Renamed "${v.name}" to "${body.name.trim()}" on ${res.records} record${res.records === 1 ? '' : 's'}.`;
    });

  const move = (list: OptionList, from: number, to: number) =>
    run(async () => {
      const ids = list.values.map((v) => v.id);
      ids.splice(to, 0, ...ids.splice(from, 1));
      await adminApi.put(`/api/option-lists/${list.category}/order`, { ids });
    });

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Dropdown lists</h2>
      </div>
      <p style={{ marginTop: 0 }}>
        The choices Sync offers in these boxes, in this order. Renaming a value changes it on every record. A retired value stays on the
        records that have it but isn't offered for new ones. People are picked from Users (Can be assigned to), not from a list.
      </p>
      {lists?.map((list) => (
        <section key={list.category} aria-labelledby={`ol-${list.category}`} style={{ marginBottom: 16 }}>
          <h3 id={`ol-${list.category}`} style={{ fontSize: 14, margin: '0 0 6px' }}>
            {list.label}
          </h3>
          <ol style={{ margin: 0, paddingLeft: 20 }}>
            {list.values.map((v, i) => (
              <li key={v.id} style={{ marginBottom: 4 }}>
                <span style={{ display: 'inline-flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
                  <input
                    aria-label={`${list.label}: ${v.name}`}
                    value={names[v.id] ?? v.name}
                    maxLength={200}
                    onChange={(e) => setNames({ ...names, [v.id]: e.target.value })}
                    style={{ width: 200, opacity: v.isActive ? 1 : 0.6 }}
                  />
                  {(names[v.id] ?? v.name).trim() !== v.name && (
                    <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => void change(list, v, { name: names[v.id] })}>
                      Rename
                    </button>
                  )}
                  {!v.isActive && <span className="pill pill-amber">Retired</span>}
                  <button type="button" className="btn btn-sm" disabled={busy} onClick={() => void change(list, v, { isActive: !v.isActive })}>
                    {v.isActive ? 'Retire' : 'Bring back'}
                  </button>
                  <button type="button" className="btn btn-sm" aria-label={`Move ${v.name} up`} disabled={busy || i === 0} onClick={() => void move(list, i, i - 1)}>
                    ↑
                  </button>
                  <button
                    type="button"
                    className="btn btn-sm"
                    aria-label={`Move ${v.name} down`}
                    disabled={busy || i === list.values.length - 1}
                    onClick={() => void move(list, i, i + 1)}
                  >
                    ↓
                  </button>
                </span>
              </li>
            ))}
          </ol>
          <form
            style={{ display: 'flex', gap: 6, marginTop: 6 }}
            onSubmit={(e) => {
              e.preventDefault();
              void add(list);
            }}
          >
            <input
              aria-label={`New ${list.label.toLowerCase()}`}
              placeholder="New value"
              maxLength={200}
              value={adding[list.category] ?? ''}
              onChange={(e) => setAdding({ ...adding, [list.category]: e.target.value })}
              style={{ width: 200 }}
            />
            <button type="submit" className="btn btn-sm" disabled={busy || !(adding[list.category] ?? '').trim()}>
              Add
            </button>
          </form>
        </section>
      ))}
      {notice && <p role="status">{notice}</p>}
      {error && (
        <p role="alert" style={{ color: 'var(--danger, #b91c1c)' }}>
          {error}
        </p>
      )}
    </div>
  );
};
