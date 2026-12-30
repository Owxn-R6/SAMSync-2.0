import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Flame, History, MessageSquare, Search } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { HotChangeDialog } from '../components/AccountLifecycleDialogs';
import { CommentThread } from '../components/CommentThread';
import { HotHistoryTable } from '../components/HotHistoryTable';
import { VendorRef } from '../components/VendorRef';
import { useRecordNotes, useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { casesForAccount } from '../data/accountCases';
import { casePriorityTone } from '../data/caseColumns';
import { HOT_LEVELS, hotLevelBadgeClass } from '../data/accountFieldOptions';
import { daysBetween, ragColour, sortHotAccounts } from '../data/hotCustomers';
import { Account, HotCustomerPeriod, SupportCase, TimelineNote } from '../types';
import { localDate } from '../utils/localDate';
import { Combobox } from '../components/Combobox';
import { MineToggle } from '../components/MineToggle';
import { SavedViews } from '../components/SavedViews';
import { isMyAccount, useMe } from '../data/mine';
import { useListState } from '../hooks/useListState';
import { useDrill } from '../hooks/useDrill';

const muted = { fontSize: 12, color: 'var(--muted)' } as const;
const compactBtn = { padding: '2px 8px', fontSize: 12 } as const;

export const HotCustomersPage: React.FC = () => {
  const { role, can } = useRole();
  const { accounts, cases, notes, addNote, deleteNote, updateAccount } = useSamSyncData();
  const canWrite = can('accounts:write');
  const hot = useMemo(() => sortHotAccounts(accounts), [accounts]);
  useRecordNotes('Account', hot.map((a) => a.id));
  useRecordNotes('Case', hot.flatMap((a) => casesForAccount(cases, a.id).map((c) => c.id)));
  const [history, setHistory] = useState<HotCustomerPeriod[]>([]);

  // Reload the log whenever a customer goes on or off HOT, or their HOT since changes
  const hotKey = hot.map((a) => `${a.id}:${a.hotSince ?? ''}:${a.hotReason ?? ''}`).join('|');
  const hotCount = accounts.filter((a) => a.isHotCustomer).length;
  const reconnects = useReconnectCount();
  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<HotCustomerPeriod[]>('/accounts/hot-history', role, [])
      .then((res) => !cancelled && setHistory(res.data))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [role, hotKey, hotCount, reconnects]);

  const counts = { red: 0, amber: 0, green: 0 };
  hot.forEach((a) => counts[ragColour(a.hotEscalationLevel)]++);

  const [search, setSearch] = useListState('hot.search', '');
  const [mineOnly, setMineOnly] = useListState('hot.mineOnly', false);
  const me = useMe();
  const hasFilters = search.trim() !== '' || mineOnly;
  const clearFilters = () => {
    setSearch('');
    setMineOnly(false);
  };
  useDrill((mine) => {
    setSearch('');
    setMineOnly(mine);
  });
  const shown = hot.filter(
    (a) => a.name.toLowerCase().includes(search.trim().toLowerCase()) && (!mineOnly || isMyAccount(me, a))
  );

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>HOT Customers</h1>
          <p className="page-desc">
            Most urgent first. Each open ServiceNow case is shown with the Flexera case raised for it.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          {(['red', 'amber', 'green'] as const).map((c) => (
            <span key={c} className={`badge badge-${c}`} style={{ fontSize: 13 }}>
              {c === 'red' ? 'Red' : c === 'amber' ? 'Amber' : 'Green'}: {counts[c]}
            </span>
          ))}
        </div>
      </div>

      {hot.length === 0 ? (
        <div className="card">
          <div className="card-body empty-state">
            <Flame size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
            <p>No HOT customers right now.</p>
          </div>
        </div>
      ) : (
        <>
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={16} strokeWidth={1.5} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search HOT customers by name"
                  placeholder="Search customers"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <MineToggle id="my-hot-accounts" label="My customers" checked={mineOnly} onChange={setMineOnly} />
              <SavedViews
                page="hot-customers"
                current={{ search, mineOnly }}
                onApply={(v) => {
                  setSearch(v.search);
                  setMineOnly(v.mineOnly);
                }}
              />
              {hasFilters && (
                <button type="button" className="btn" onClick={clearFilters}>
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {shown.length} of {hot.length} HOT customers
            </span>
          </div>
          {shown.length === 0 ? (
            <div className="card">
              <div className="card-body empty-state">
                <p>No HOT customers match your current search or filters.</p>
                <button type="button" className="btn" onClick={clearFilters}>
                  Clear filters
                </button>
              </div>
            </div>
          ) : (
            shown.map((acc) => (
              <HotCustomerCard
                key={acc.id}
                account={acc}
                cases={cases}
                notes={notes}
                history={history.filter((h) => h.accountId === acc.id)}
                canWrite={canWrite}
                canWriteCases={can('cases:write')}
                onAddNote={addNote}
                onDeleteNote={deleteNote}
                onSave={updateAccount}
              />
            ))
          )}
        </>
      )}
    </div>
  );
};

interface CardProps {
  account: Account;
  cases: SupportCase[];
  notes: TimelineNote[];
  history: HotCustomerPeriod[];
  canWrite: boolean;
  canWriteCases: boolean;
  onAddNote: (note: TimelineNote) => Promise<void>;
  onDeleteNote: (noteId: string) => Promise<void>;
  onSave: (account: Account) => Promise<void>;
}

const HotCustomerCard: React.FC<CardProps> = ({
  account,
  cases,
  notes,
  history,
  canWrite,
  canWriteCases,
  onAddNote,
  onDeleteNote,
  onSave,
}) => {
  const [panel, setPanel] = useState<'notes' | 'history' | null>(null);
  const [openCaseNotes, setOpenCaseNotes] = useState<string | null>(null);
  const [removing, setRemoving] = useState(false);
  const { showToast } = useToast();
  // For the inline date and level controls. The Remove HOT dialog shows its own errors.
  const saveInline = (next: Account, what: string) =>
    void onSave(next).then(
      () => showToast(`Saved ${what} for ${next.name}`),
      (err) => showToast(err instanceof Error ? err.message : `Failed to save ${next.name}.`, 'error')
    );
  const colour = ragColour(account.hotEscalationLevel);
  const days = daysBetween(account.hotSince, null);
  const openCases = casesForAccount(cases, account.id).filter((c) => c.isActive && !c.isVendorCase);
  const accountNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === account.id);
  const notesFor = (caseId: string) => notes.filter((n) => n.entityType === 'Case' && n.entityId === caseId);
  const toggle = (p: 'notes' | 'history') => setPanel(panel === p ? null : p);

  return (
    <div className="card" style={{ borderLeft: `5px solid var(--${colour}-fg)`, marginBottom: 10 }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap', padding: '8px 12px' }}>
        <span className={`badge ${hotLevelBadgeClass(account.hotEscalationLevel)}`}>
          <Flame size={12} aria-hidden="true" /> {account.hotEscalationLevel || 'Red'}
        </span>
        <Link to={`/accounts/${account.id}`} className="table-link" style={{ fontWeight: 700, fontSize: 14 }}>
          {account.name}
        </Link>
        <span style={muted}>
          {days === null ? 'HOT since not recorded' : `HOT ${days} day${days === 1 ? '' : 's'}`}
        </span>
        <span
          style={{ ...muted, flex: '1 1 200px', minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}
          title={account.hotReason}
        >
          {account.hotReason ? `Why: ${account.hotReason}` : 'No reason recorded'}
        </span>
        <div className="hot-actions">
          <input
            type="date"
            className="input"
            aria-label={`HOT since for ${account.name}`}
            title="HOT since"
            style={{ width: 'auto', padding: '2px 6px', fontSize: 12 }}
            disabled={!canWrite}
            max={localDate()}
            value={account.hotSince?.slice(0, 10) ?? ''}
            onChange={(e) => e.target.value && saveInline({ ...account, hotSince: e.target.value }, 'HOT since')}
          />
          <Combobox
            className="select"
            aria-label={`HOT level for ${account.name}`}
            style={{ width: 'auto', padding: '2px 6px', fontSize: 12 }}
            disabled={!canWrite}
            value={account.hotEscalationLevel ?? ''}
            onChange={(e) => saveInline({ ...account, hotEscalationLevel: e.target.value || undefined }, 'HOT level')}
          >
            {!HOT_LEVELS.includes(account.hotEscalationLevel as (typeof HOT_LEVELS)[number]) && (
              <option value={account.hotEscalationLevel ?? ''}>{account.hotEscalationLevel || 'No level'}</option>
            )}
            {['Red', 'Amber', 'Green'].map((l) => (
              <option key={l} value={l}>
                {l}
              </option>
            ))}
          </Combobox>
          <button type="button" className="btn" style={compactBtn} aria-expanded={panel === 'notes'} onClick={() => toggle('notes')}>
            <MessageSquare size={12} aria-hidden="true" /> Notes ({accountNotes.length})
          </button>
          <button type="button" className="btn" style={compactBtn} aria-expanded={panel === 'history'} onClick={() => toggle('history')}>
            <History size={12} aria-hidden="true" /> History ({history.length})
          </button>
          {canWrite && (
            <button type="button" className="btn" style={compactBtn} onClick={() => setRemoving(true)}>
              Remove HOT
            </button>
          )}
        </div>
      </div>

      <div style={{ padding: '0 12px 8px' }}>
        {openCases.length === 0 ? (
          <span style={muted}>No open cases</span>
        ) : (
          <table className="data-table" style={{ fontSize: 13 }}>
            <thead>
              <tr>
                <th>ServiceNow case</th>
                <th>Flexera case</th>
                <th>Description</th>
                <th>State</th>
                <th>Priority</th>
                <th>Assigned</th>
                <th>Notes</th>
              </tr>
            </thead>
            <tbody>
              {openCases.map((c) => {
                const caseNotes = notesFor(c.id);
                const open = openCaseNotes === c.id;
                return (
                  <React.Fragment key={c.id}>
                    <tr>
                      <td>
                        <Link to={`/cases/${c.id}`} className="table-link">
                          {c.caseNumber}
                        </Link>
                      </td>
                      <td>
                        <VendorRef supportCase={c} cases={cases} />
                      </td>
                      <td style={{ maxWidth: 320, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={c.shortDescription}>
                        {c.shortDescription}
                      </td>
                      <td>{c.state}</td>
                      <td>
                        <span className={`badge badge-${casePriorityTone(c.priority)}`}>{c.priority}</span>
                      </td>
                      <td>{c.assignedUser}</td>
                      <td style={{ maxWidth: 240, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                        <button
                          type="button"
                          className="btn"
                          style={compactBtn}
                          aria-expanded={open}
                          aria-label={`${caseNotes.length} Notes for ${c.caseNumber}`}
                          onClick={() => setOpenCaseNotes(open ? null : c.id)}
                        >
                          <MessageSquare size={12} aria-hidden="true" /> {caseNotes.length}
                        </button>{' '}
                        {caseNotes[0] && (
                          <span style={muted} title={caseNotes[0].body}>
                            {caseNotes[0].body}
                          </span>
                        )}
                      </td>
                    </tr>
                    {open && (
                      <tr>
                        <td colSpan={7}>
                          <CommentThread
                            entityType="Case"
                            entityId={c.id}
                            notes={caseNotes}
                            onAddNote={onAddNote}
                            onDeleteNote={onDeleteNote}
                            canWrite={canWriteCases}
                          />
                        </td>
                      </tr>
                    )}
                  </React.Fragment>
                );
              })}
            </tbody>
          </table>
        )}

        {panel === 'notes' && (
          <div style={{ marginTop: 8 }}>
            <CommentThread
              entityType="Account"
              entityId={account.id}
              notes={accountNotes}
              onAddNote={onAddNote}
              onDeleteNote={onDeleteNote}
              canWrite={canWrite}
            />
          </div>
        )}
        {panel === 'history' && (
          <div style={{ marginTop: 8 }}>
            <HotHistoryTable history={history} />
          </div>
        )}
      </div>

      {removing && (
        <HotChangeDialog
          accountName={account.name}
          mode="off"
          onClose={() => setRemoving(false)}
          onConfirm={async (resolution) => {
            await onSave({ ...account, isHotCustomer: false, hotSince: undefined, hotResolution: resolution });
            setRemoving(false);
          }}
        />
      )}
    </div>
  );
};
