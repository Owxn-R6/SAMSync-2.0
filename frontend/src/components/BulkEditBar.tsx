import { useState } from 'react';
import { X } from 'lucide-react';
import { ApiError, apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { AccountManagerInput } from './AccountManagerInput';
import { BULK_FIELDS, type BulkField, type BulkRecordType } from '../data/bulkFields';
import { personOptions } from '../data/people';
import { useOptionLists } from '../data/optionLists';
import { Combobox } from './Combobox';

interface BulkFailure {
  id: string;
  name: string;
  errors: string[];
}

interface Props {
  recordType: BulkRecordType;
  /** Plural, for messages: "customers". Dropping the "s" gives the singular, which holds for every list that uses this. */
  noun: string;
  /** The rows the list shows now, for "Select all shown". */
  shownIds: readonly string[];
  selected: ReadonlySet<string>;
  onSelect: (ids: Set<string>) => void;
  /** Issue #693: fields the selected rows can't change, by key, with why. Only honoured for fields picked from a list. */
  locked?: Readonly<Record<string, string | undefined>>;
}

/** Issue #403: set fields on every ticked row at once. Only rendered for users with the Bulk data permission. */
export function BulkEditBar({ recordType, noun, shownIds, selected, onSelect, locked = {} }: Props) {
  const { role } = useRole();
  const { retryLoad, users } = useSamSyncData();
  const { showToast } = useToast();
  const lists = useOptionLists();
  const fields = BULK_FIELDS[recordType].map((f) => (f.list ? { ...f, options: lists[f.list] } : f));
  const count = (n: number) => `${n} ${n === 1 ? noun.slice(0, -1) : noun}`;
  const [values, setValues] = useState<Record<string, string>>({});
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<{ message: string; failures: BulkFailure[] } | null>(null);

  const allShown = shownIds.length > 0 && shownIds.every((id) => selected.has(id));
  // Blank means "leave as it is"
  const picked = fields.filter((f) => !locked[f.key] && (values[f.key] ?? '') !== '');
  const choices = (f: BulkField) =>
    // The only people field is a case's assignee
    f.options === 'people' ? personOptions(users, 'cases') : (f.options === 'yesno' ? ['Yes', 'No'] : (f.options as readonly string[])).map((o) => ({ value: o, label: o }));
  const changes = Object.fromEntries(picked.map((f) => [f.key, f.options === 'yesno' ? values[f.key] === 'Yes' : values[f.key]]));

  const apply = async () => {
    setBusy(true);
    setError(null);
    try {
      const res = await apiJson<{ updated: number }>('/bulk-update', role, {
        method: 'POST',
        body: { recordType, ids: [...selected], changes },
      });
      showToast(`Updated ${count(res.updated)}`);
      onSelect(new Set());
      setValues({});
      retryLoad();
    } catch (err) {
      const data = err instanceof ApiError ? (err.data as { failures?: BulkFailure[] } | undefined) : undefined;
      const failures = Array.isArray(data?.failures) ? data.failures : [];
      setError({
        message: failures.length
          ? `Nothing was saved: ${failures.length} of ${count(selected.size)} can't take this change.`
          : err instanceof Error ? err.message : 'The bulk update failed. Nothing was saved.',
        failures,
      });
    } finally {
      setBusy(false);
      setConfirming(false);
    }
  };

  return (
    <div className="bulk-bar" role="region" aria-label="Bulk update" style={{ display: 'flex', flexWrap: 'wrap', gap: 8, alignItems: 'center', margin: '8px 0' }}>
      <label style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
        <input type="checkbox" checked={allShown} onChange={() => onSelect(allShown ? new Set() : new Set(shownIds))} />
        Select all shown ({shownIds.length})
      </label>
      {selected.size > 0 && (
        <>
          <strong>{selected.size} selected</strong>
          {fields.map((f) =>
            f.names ? (
              <AccountManagerInput
                key={f.key}
                namesUrl={f.names}
                aria-label={f.label}
                placeholder={`${f.label}: no change`}
                value={values[f.key] ?? ''}
                onChange={(v) => setValues({ ...values, [f.key]: v })}
              />
            ) : f.options === 'text' ? (
              <input
                key={f.key}
                className="input"
                aria-label={f.label}
                placeholder={`${f.label}: no change`}
                value={values[f.key] ?? ''}
                onChange={(e) => setValues({ ...values, [f.key]: e.target.value })}
              />
            ) : (
              <Combobox
                key={f.key}
                className="input"
                aria-label={f.label}
                disabled={!!locked[f.key]}
                value={locked[f.key] ? '' : (values[f.key] ?? '')}
                onChange={(e) => setValues({ ...values, [f.key]: e.target.value })}
              >
                <option value="">{f.label}: {locked[f.key] ?? 'no change'}</option>
                {choices(f).map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
            )
          )}
          <button type="button" className="btn btn-primary" disabled={picked.length === 0} onClick={() => setConfirming(true)}>
            Review changes
          </button>
          <button type="button" className="btn" onClick={() => onSelect(new Set())}>
            Clear selection
          </button>
        </>
      )}
      {error && (
        <div className="alert-error" role="alert" style={{ flexBasis: '100%' }}>
          {error.message}
          {error.failures.length > 0 && (
            <ul>
              {error.failures.map((f) => (
                <li key={f.id}>
                  {f.name || f.id}: {f.errors.join(' ')}
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
      {confirming && (
        <div className="overlay-center" data-dismiss onClick={() => setConfirming(false)}>
          <div className="modal" role="dialog" aria-modal="true" aria-labelledby="bulk-confirm-title" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h3 id="bulk-confirm-title">
                Change {count(selected.size)}?
              </h3>
              <button type="button" className="btn-icon" aria-label="Close" onClick={() => setConfirming(false)}>
                <X size={18} />
              </button>
            </div>
            <div className="modal-body">
              <p>Every selected record gets these values. If any of them can't take the change, nothing is saved.</p>
              <ul>
                {picked.map((f) => (
                  <li key={f.key}>
                    {f.label}: <strong>{choices(f).find((o) => o.value === values[f.key])?.label ?? values[f.key]}</strong>
                  </li>
                ))}
              </ul>
            </div>
            <div className="modal-footer">
              <button type="button" className="btn" onClick={() => setConfirming(false)}>
                Cancel
              </button>
              <button type="button" className="btn btn-primary" disabled={busy} onClick={apply}>
                {busy ? 'Saving...' : `Change ${count(selected.size)}`}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

/** The tick box for one row, as the row's last cell so the list's column hiding (by position) is unaffected. */
export function BulkCheckboxCell({ id, label, selected, onSelect }: { id: string; label: string; selected: ReadonlySet<string>; onSelect: (ids: Set<string>) => void }) {
  return (
    // Rows that open a record on click must not open it when the box is ticked
    <td onClick={(e) => e.stopPropagation()}>
      <input
        type="checkbox"
        aria-label={`Select ${label}`}
        checked={selected.has(id)}
        onChange={() => {
          const next = new Set(selected);
          if (!next.delete(id)) next.add(id);
          onSelect(next);
        }}
      />
    </td>
  );
}
