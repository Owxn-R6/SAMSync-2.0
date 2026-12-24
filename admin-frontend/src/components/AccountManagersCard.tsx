import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { Combobox } from './Combobox';

interface AccountManager {
  name: string;
  customers: number;
}

/**
 * Issue #489: the account manager names in use (the list keeps itself: a name no customer has any more drops off), and
 * merging two spellings of one person. Every customer with the old spelling gets the kept one.
 */
export const AccountManagersCard: React.FC = () => {
  const [managers, setManagers] = useState<AccountManager[] | null>(null);
  const [available, setAvailable] = useState(true);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  const load = () =>
    adminApi
      .get<{ available: boolean; managers: AccountManager[] }>('/api/account-managers')
      .then((r) => {
        setAvailable(r.available);
        setManagers(r.managers);
      })
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const merge = async () => {
    setBusy(true);
    setError('');
    setMessage('');
    try {
      const r = await adminApi.post<{ customers: number }>('/api/account-managers/merge', { from, to });
      setMessage(`Merged "${from}" into "${to.trim()}": ${r.customers} customer${r.customers === 1 ? '' : 's'} changed.`);
      setFrom('');
      setTo('');
      await load();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Account managers</h2>
      </div>
      {!available ? (
        <p>Account managers need the PostgreSQL database.</p>
      ) : (
        <>
          <p style={{ color: 'var(--muted)', fontSize: 12.5 }}>
            The names Sync suggests for Account Manager. A name is added when a customer is given it and removed when no customer has it.
            Merge two spellings of the same person: every customer with the first gets the second, and ServiceNow won't change it back.
          </p>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginBottom: 8 }}>
            <label>
              Merge{' '}
              <Combobox className="input" aria-label="Name to merge" value={from} onChange={(e) => setFrom(e.target.value)} disabled={!managers}>
                <option value="">Choose a name</option>
                {managers?.map((m) => (
                  <option key={m.name} value={m.name}>
                    {m.name} ({m.customers})
                  </option>
                ))}
              </Combobox>
            </label>
            <label>
              into{' '}
              <input className="input" list="account-manager-names" value={to} onChange={(e) => setTo(e.target.value)} placeholder="Name to keep" />
            </label>
            <datalist id="account-manager-names">
              {managers?.filter((m) => m.name !== from).map((m) => <option key={m.name} value={m.name} />)}
            </datalist>
            <button type="button" className="btn btn-primary" disabled={!from || !to.trim() || busy} onClick={() => void merge()}>
              Merge
            </button>
          </div>
          {managers && <p style={{ fontSize: 12.5 }}>{managers.length} name{managers.length === 1 ? '' : 's'} in use.</p>}
        </>
      )}
      {message && <p role="status">{message}</p>}
      {error && (
        <p role="alert" style={{ color: 'var(--danger, #b91c1c)' }}>
          {error}
        </p>
      )}
    </div>
  );
};
