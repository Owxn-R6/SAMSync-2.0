import { useState } from 'react';
import { Search, UserPlus } from 'lucide-react';
import { SortFilterHead } from './TableControls';
import { BulkCheckboxCell, BulkEditBar } from './BulkEditBar';
import type { TableControls } from './useTableControls';
import type { AccountContact } from '../types';
import { formatDate } from '../utils/localDate';

const PREVIEW_COUNT = 5;
const roleRank = (c: AccountContact) => (c.contactRole === 'Main' ? 0 : c.contactRole === 'Backup' ? 1 : 2);

interface Props {
  /** All of the account's contacts, sorted and column-filtered. */
  table: TableControls<AccountContact>;
  canWrite: boolean;
  /** Issue #403: Admins with Bulk data can tick contacts and change them together. */
  canBulkEdit?: boolean;
  onAdd: () => void;
  onEdit: (contact: AccountContact) => void;
}

/** The account page's contacts list: the first few, with a search across all of them. */
export function AccountContactsCard({ table, canWrite, canBulkEdit = false, onAdd, onEdit }: Props) {
  const [search, setSearch] = useState('');
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [showAll, setShowAll] = useState(false);

  const needle = search.trim().toLowerCase();
  // Until a column is sorted, Main and Backup lead so they are never behind "Show all"
  const rows = table.sort ? table.rows : [...table.rows].sort((a, b) => roleRank(a) - roleRank(b));
  const matches = needle
    ? rows.filter((c) =>
        [c.fullName, c.email, c.applicationUsername, c.applicationRole, c.accountPermission, c.contactRole, c.stakeholderRole].some((v) =>
          v?.toLowerCase().includes(needle),
        ),
      )
    : rows;
  const shown = showAll ? matches : matches.slice(0, PREVIEW_COUNT);

  return (
    <div className="card">
      <div className="card-header">
        <h3>Contacts ({table.total})</h3>
        {canWrite && (
          <button className="btn" style={{ padding: '4px 9px', fontSize: 12 }} onClick={onAdd}>
            <UserPlus size={13} /> Add
          </button>
        )}
      </div>
      <div className="card-body" style={{ padding: 0 }}>
        {table.total > 0 && (
          <div style={{ fontSize: 11.5, color: 'var(--muted)', padding: '10px 10px 0' }}>
            {table.rows.some((c) => c.contactRole === 'Main') || table.isFiltered
              ? "Main is ServiceNow's primary contact, or the lead contact if ServiceNow has none. Backup is the contact updated most recently after them."
              : 'No main contact yet. Tick a lead contact, or bring contacts in from ServiceNow.'}
          </div>
        )}
        <div className="search-box" style={{ margin: 10 }}>
          <Search size={16} strokeWidth={1.5} aria-hidden="true" />
          <input
            type="search"
            className="input"
            style={{ width: '100%', minWidth: 0 }}
            aria-label="Search all contacts by name, email, username or role"
            placeholder="Search contacts"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
        </div>
        {canBulkEdit && (
          <div style={{ padding: '0 10px' }}>
            <BulkEditBar recordType="contacts" noun="contacts" shownIds={shown.map((c) => c.id)} selected={selected} onSelect={setSelected} />
          </div>
        )}
        <table className="data-table">
          <SortFilterHead table={table} trailingCells={canBulkEdit ? 1 : 0} />
          <tbody>
            {shown.map((c) => (
              <tr key={c.id} className="clickable" onClick={() => onEdit(c)}>
                <td>
                  <div style={{ fontWeight: 600 }}>
                    {/* The click bubbles to the row; the button is there so the keyboard can open a contact */}
                    <button type="button" style={{ background: 'none', border: 0, padding: 0, font: 'inherit', color: 'inherit', cursor: 'pointer', textAlign: 'left' }}>
                      {c.fullName}
                    </button>
                    {c.contactRole && (
                      <span className={`badge ${c.contactRole === 'Main' ? 'badge-blue' : 'badge-gray'}`} style={{ marginLeft: 6 }}>
                        {c.contactRole}
                      </span>
                    )}
                    {c.stakeholderRole && (
                      <span className={`badge ${c.stakeholderRole === 'Detractor' ? 'badge-red' : 'badge-gray'}`} style={{ marginLeft: 6 }}>
                        {c.stakeholderRole}
                      </span>
                    )}
                    {c.influence && (
                      <span className="badge badge-gray" style={{ marginLeft: 6 }}>
                        {c.influence} influence
                      </span>
                    )}
                  </div>
                  <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>{c.email}</div>
                  {c.lastSpokeTo && <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>Last spoke to {formatDate(c.lastSpokeTo)}</div>}
                </td>
                <td>{c.accountPermission}</td>
                <td>
                  {c.flagOnHealthcheck ? (
                    <span className="badge badge-amber">90d+</span>
                  ) : (
                    <span className="badge badge-green">Active</span>
                  )}
                </td>
                {canBulkEdit && <BulkCheckboxCell id={c.id} label={c.fullName} selected={selected} onSelect={setSelected} />}
              </tr>
            ))}
          </tbody>
        </table>
        <div role="status" style={{ padding: needle && matches.length === 0 ? 12 : 0, color: 'var(--muted)' }}>
          {needle && matches.length === 0 ? 'No contacts match your search.' : ''}
        </div>
        {matches.length > PREVIEW_COUNT && (
          <div style={{ padding: 10 }}>
            <button type="button" className="btn" aria-expanded={showAll} onClick={() => setShowAll(!showAll)}>
              {showAll ? 'Show fewer' : `Show all (${matches.length})`}
            </button>
          </div>
        )}
      </div>
    </div>
  );
}
