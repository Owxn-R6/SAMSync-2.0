import React, { useState } from 'react';
import { adminApi, ApiError } from '../api/adminApi';
import { AccountOption } from '../types';
import { likelyDuplicates } from './vendors';

interface NewCustomerFormProps {
  accounts: AccountOption[];
  // A customer to use: the new one, or an existing one picked instead
  onPicked: (account: AccountOption, isNew: boolean) => void;
  onCancel: () => void;
}

/** Issue #402: add a customer from the connection form. It's created in live straight away, like the connection. */
export const NewCustomerForm: React.FC<NewCustomerFormProps> = ({ accounts, onPicked, onCancel }) => {
  const [name, setName] = useState('');
  const [serviceNowId, setServiceNowId] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [clash, setClash] = useState<AccountOption | null>(null);
  const close = likelyDuplicates(name, accounts);
  const suggestions = clash && !close.some((a) => a.id === clash.id) ? [clash, ...close] : close;

  const create = async () => {
    if (busy) return;
    if (!name.trim()) {
      setError('Type the customer name.');
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const created = await adminApi.post<AccountOption>('/api/connections/customers', {
        name: name.trim(),
        serviceNowAccountId: serviceNowId.trim() || null,
      });
      onPicked(created, true);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : "Couldn't create the customer.");
      const existing = err instanceof ApiError && err.status === 409 ? (err.body?.account as AccountOption | undefined) : undefined;
      if (existing) setClash(existing);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="field" style={{ gridColumn: '1 / -1' }} role="group" aria-label="New customer">
      <div className="form-grid">
        <div className="field">
          <label htmlFor="new-customer-name">New customer name</label>
          <input id="new-customer-name" type="text" autoFocus value={name} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="field">
          <label htmlFor="new-customer-sn">ServiceNow account ID (optional)</label>
          <input id="new-customer-sn" type="text" autoComplete="off" spellCheck={false} value={serviceNowId} onChange={(e) => setServiceNowId(e.target.value)} />
        </div>
      </div>
      {suggestions.length > 0 && (
        <div className="banner banner-warn" role="status">
          <strong>This looks like a customer that already exists.</strong> Use it instead?{' '}
          {suggestions.map((a) => (
            <button key={a.id} type="button" className="btn btn-sm" onClick={() => onPicked(a, false)}>
              Use {a.name}
            </button>
          ))}
        </div>
      )}
      {error && (
        <div className="banner banner-error" role="alert">
          {error}
        </div>
      )}
      <div style={{ display: 'flex', gap: 8 }}>
        <button type="button" className="btn btn-primary btn-sm" disabled={busy} onClick={() => void create()}>
          {busy ? 'Creating…' : 'Create customer'}
        </button>
        <button type="button" className="btn btn-sm" onClick={onCancel}>
          Cancel
        </button>
      </div>
    </div>
  );
};
