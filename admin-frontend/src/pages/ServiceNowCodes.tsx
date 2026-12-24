import { useEffect, useState } from 'react';
import { adminApi, ApiError } from '../api/adminApi';
import { FIELDS, FoundCodes, foundMessage, missingCodes, ServiceNowCode } from './foundCodes';
import { Combobox } from '../components/Combobox';

// Issue #21: which ServiceNow code each SAMSync label becomes. Empty until the codes are known.
export function ServiceNowCodes({ onSaved }: { onSaved: () => void }) {
  // null until loaded, so a failed load can never be saved over the table
  const [rows, setRows] = useState<ServiceNowCode[] | null>(null);
  const [message, setMessage] = useState('');
  const [saving, setSaving] = useState(false);
  const fail = (err: unknown) => setMessage(err instanceof ApiError ? err.message : 'Something went wrong.');

  useEffect(() => {
    adminApi.get<{ mappings: ServiceNowCode[] }>('/api/servicenow-codes').then((r) => setRows(r.mappings ?? []), fail);
  }, []);

  const change = (i: number, patch: Partial<ServiceNowCode>) => {
    setRows((current) => current!.map((row, n) => (n === i ? { ...row, ...patch } : row)));
    setMessage('');
  };

  const save = async () => {
    setSaving(true);
    try {
      setRows((await adminApi.put<{ mappings: ServiceNowCode[] }>('/api/servicenow-codes', { mappings: rows })).mappings);
      setMessage('Saved.');
      onSaved();
    } catch (err) {
      fail(err);
    } finally {
      setSaving(false);
    }
  };

  // Only adds rows to the table on screen: Save codes is still what saves them
  const fillIn = async () => {
    setSaving(true);
    try {
      const found = await adminApi.get<FoundCodes>('/api/servicenow-codes/found');
      setRows((current) => [...current!, ...missingCodes(current!, found.mappings)]);
      setMessage(foundMessage(missingCodes(rows!, found.mappings).length, found));
    } catch (err) {
      fail(err);
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="card">
      <div className="card-header">
        <div>
          <h2 className="card-title">ServiceNow codes</h2>
          <p style={{ fontSize: 12, color: 'var(--muted)', margin: 0 }}>
            The code ServiceNow uses for each Sync label. A label with no code is shown as it is, and flagged below.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button
            type="button"
            className="btn btn-sm"
            disabled={!rows || saving}
            onClick={() => void fillIn()}
            title="Adds the priority and state codes found in the ServiceNow cases already brought in. Nothing is saved until you press Save codes."
          >
            Fill in from ServiceNow
          </button>
          <button type="button" className="btn btn-sm" disabled={!rows} onClick={() => setRows([...rows!, { field: 'category', label: '', code: '' }])}>
            Add row
          </button>
          <button type="button" className="btn btn-sm btn-primary" disabled={!rows || saving} onClick={() => void save()}>
            {saving ? 'Working...' : 'Save codes'}
          </button>
        </div>
      </div>
      {message && <p role="status" style={{ fontSize: 12, padding: '0 16px' }}>{message}</p>}
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Field</th>
              <th>Sync label</th>
              <th>ServiceNow code</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            {rows?.length === 0 && (
              <tr>
                <td colSpan={4} style={{ color: 'var(--muted)' }}>No codes yet.</td>
              </tr>
            )}
            {rows?.map((row, i) => (
              <tr key={i}>
                <td>
                  <Combobox aria-label={`Field, row ${i + 1}`} value={row.field} onChange={(e) => change(i, { field: e.target.value })}>
                    {FIELDS.map((f) => (
                      <option key={f} value={f}>{f}</option>
                    ))}
                  </Combobox>
                </td>
                <td>
                  <input type="text" aria-label={`Sync label, row ${i + 1}`} value={row.label} maxLength={200} onChange={(e) => change(i, { label: e.target.value })} />
                </td>
                <td>
                  <input type="text" aria-label={`ServiceNow code, row ${i + 1}`} value={row.code} maxLength={200} onChange={(e) => change(i, { code: e.target.value })} />
                </td>
                <td>
                  <button type="button" className="btn btn-sm" aria-label={`Remove row ${i + 1}`} onClick={() => setRows(rows.filter((_, n) => n !== i))}>
                    Remove
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
