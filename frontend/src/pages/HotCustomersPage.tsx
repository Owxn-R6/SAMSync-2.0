import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { ChevronDown, ChevronRight, Flame, History, MessageSquare } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { CommentThread } from '../components/CommentThread';
import { VendorRef } from '../components/VendorRef';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { casesForAccount } from '../data/accountCases';
import { HOT_LEVELS, hotLevelBadgeClass } from '../data/accountFieldOptions';
import { daysBetween, describeDuration, ragColour, sortHotAccounts } from '../data/hotCustomers';
import { formatTableDate } from '../utils/tableControls';
import { Account, HotCustomerPeriod, SupportCase, TimelineNote } from '../types';

const today = () => new Date().toISOString().slice(0, 10);

export const HotCustomersPage: React.FC = () => {
  const { role, can } = useRole();
  const { accounts, cases, notes, addNote, deleteNote, updateAccount } = useSamSyncData();
  const canWrite = can('accounts:write');
  const hot = useMemo(() => sortHotAccounts(accounts), [accounts]);
  const [history, setHistory] = useState<HotCustomerPeriod[]>([]);

  // Reload the log whenever a customer goes on or off HOT, or their HOT since changes
  const hotKey = hot.map((a) => `${a.id}:${a.hotSince ?? ''}`).join('|');
  const hotCount = accounts.filter((a) => a.isHotCustomer).length;
  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<HotCustomerPeriod[]>('/accounts/hot-history', role, [])
      .then((res) => !cancelled && setHistory(res.data))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [role, hotKey, hotCount]);

  const counts = { red: 0, amber: 0, green: 0 };
  hot.forEach((a) => counts[ragColour(a.hotEscalationLevel)]++);

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>HOT Customers</h1>
          <p className="page-desc">
            Customers on HOT escalation, most urgent first, with their open cases and the vendor case raised for each.
          </p>
        </div>
      </div>

      <div className="kpi-grid">
        {(['red', 'amber', 'green'] as const).map((c) => (
          <div key={c} className="kpi-card" style={{ borderLeft: `4px solid var(--${c}-fg)` }}>
            <div className="kpi-label">{c === 'red' ? 'Red' : c === 'amber' ? 'Amber' : 'Green'}</div>
            <div className="kpi-value">{counts[c]}</div>
          </div>
        ))}
      </div>

      {hot.length === 0 ? (
        <div className="card">
          <div className="card-body empty-state">
            <Flame size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
            <p>No HOT customers right now.</p>
          </div>
        </div>
      ) : (
        hot.map((acc) => (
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
  onAddNote: (note: TimelineNote) => void;
  onDeleteNote: (noteId: string) => void;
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
  const [showHistory, setShowHistory] = useState(false);
  const [openNotes, setOpenNotes] = useState<string | null>(null);
  const colour = ragColour(account.hotEscalationLevel);
  const days = daysBetween(account.hotSince, null);
  const openCases = casesForAccount(cases, account.id).filter((c) => c.isActive && !c.isVendorCase);
  const accountNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === account.id);
  const notesFor = (caseId: string) => notes.filter((n) => n.entityType === 'Case' && n.entityId === caseId);

  const removeHot = () => {
    if (window.confirm(`Take ${account.name} off HOT? The spell is closed and kept in its HOT history.`)) {
      void onSave({ ...account, isHotCustomer: false, hotSince: undefined });
    }
  };

  return (
    <div className="card" style={{ borderLeft: `6px solid var(--${colour}-fg)`, marginBottom: 16 }}>
      <div className="card-header" style={{ flexWrap: 'wrap', gap: 12 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
          <span className={`badge ${hotLevelBadgeClass(account.hotEscalationLevel)}`}>
            <Flame size={12} aria-hidden="true" /> {account.hotEscalationLevel || 'Red'}
          </span>
          <h3 style={{ margin: 0 }}>
            <Link to={`/accounts/${account.id}`} className="table-link">
              {account.name}
            </Link>
          </h3>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
          <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
            HOT since
            <input
              type="date"
              className="input"
              style={{ width: 'auto' }}
              disabled={!canWrite}
              max={today()}
              value={account.hotSince?.slice(0, 10) ?? ''}
              onChange={(e) => e.target.value && void onSave({ ...account, hotSince: e.target.value })}
            />
          </label>
          <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
            {days === null ? 'Start not recorded' : `HOT for ${days} day${days === 1 ? '' : 's'}`}
          </span>
          <select
            className="select"
            aria-label={`HOT level for ${account.name}`}
            style={{ width: 'auto' }}
            disabled={!canWrite}
            value={account.hotEscalationLevel ?? ''}
            onChange={(e) => void onSave({ ...account, hotEscalationLevel: e.target.value || undefined })}
          >
            {!HOT_LEVELS.includes(account.hotEscalationLevel as (typeof HOT_LEVELS)[number]) && (
              <option value={account.hotEscalationLevel ?? ''}>{account.hotEscalationLevel || 'No level'}</option>
            )}
            {['Red', 'Amber', 'Green'].map((l) => (
              <option key={l} value={l}>
                {l}
              </option>
            ))}
          </select>
          {canWrite && (
            <button type="button" className="btn" onClick={removeHot}>
              Remove HOT
            </button>
          )}
        </div>
      </div>

      <div className="card-body" style={{ display: 'grid', gridTemplateColumns: 'minmax(0, 2fr) minmax(0, 1fr)', gap: 20 }}>
        <div>
          <h4 style={{ marginTop: 0 }}>Open cases ({openCases.length})</h4>
          {openCases.length === 0 ? (
            <p className="page-desc">No open cases.</p>
          ) : (
            <table className="data-table">
              <thead>
                <tr>
                  <th>ServiceNow case</th>
                  <th>Flexera case</th>
                  <th>State</th>
                  <th>Priority</th>
                  <th>Assigned</th>
                  <th>Notes</th>
                </tr>
              </thead>
              <tbody>
                {openCases.map((c) => {
                  const caseNotes = notesFor(c.id);
                  const open = openNotes === c.id;
                  return (
                    <React.Fragment key={c.id}>
                      <tr>
                        <td>
                          <Link to={`/cases/${c.id}`} className="table-link">
                            {c.caseNumber}
                          </Link>
                          <div style={{ fontSize: 12, color: 'var(--muted)' }}>{c.shortDescription}</div>
                        </td>
                        <td>
                          <VendorRef supportCase={c} cases={cases} />
                        </td>
                        <td>{c.state}</td>
                        <td>
                          <span className={`badge ${c.priority === 'P1' ? 'badge-red' : 'badge-amber'}`}>{c.priority}</span>
                        </td>
                        <td>{c.assignedUser}</td>
                        <td style={{ maxWidth: 260 }}>
                          <button
                            type="button"
                            className="btn"
                            aria-expanded={open}
                            onClick={() => setOpenNotes(open ? null : c.id)}
                          >
                            <MessageSquare size={13} aria-hidden="true" /> {caseNotes.length}
                          </button>
                          {caseNotes[0] && (
                            <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 4 }} title={caseNotes[0].body}>
                              {caseNotes[0].body.length > 80 ? `${caseNotes[0].body.slice(0, 80)}…` : caseNotes[0].body}
                            </div>
                          )}
                        </td>
                      </tr>
                      {open && (
                        <tr>
                          <td colSpan={6}>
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

          <button
            type="button"
            className="btn"
            style={{ marginTop: 16 }}
            aria-expanded={showHistory}
            onClick={() => setShowHistory(!showHistory)}
          >
            {showHistory ? <ChevronDown size={14} /> : <ChevronRight size={14} />}
            <History size={14} aria-hidden="true" /> HOT history ({history.length})
          </button>
          {showHistory &&
            (history.length === 0 ? (
              <p className="page-desc">No HOT history recorded yet.</p>
            ) : (
              <table className="data-table" style={{ marginTop: 8 }}>
                <thead>
                  <tr>
                    <th>Made HOT</th>
                    <th>Level</th>
                    <th>Taken off HOT</th>
                    <th>Length</th>
                  </tr>
                </thead>
                <tbody>
                  {history.map((h) => (
                    <tr key={h.id}>
                      <td>
                        {h.startedAt ? formatTableDate(h.startedAt) : 'Not recorded'}
                        {h.startedBy && <div style={{ fontSize: 12, color: 'var(--muted)' }}>by {h.startedBy}</div>}
                      </td>
                      <td>{h.levelAtStart ?? ''}</td>
                      <td>
                        {h.endedAt ? formatTableDate(h.endedAt) : 'Still HOT'}
                        {h.endedBy && <div style={{ fontSize: 12, color: 'var(--muted)' }}>by {h.endedBy}</div>}
                      </td>
                      <td>{describeDuration(h)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ))}
        </div>

        <div>
          <h4 style={{ marginTop: 0 }}>Customer notes ({accountNotes.length})</h4>
          <CommentThread
            entityType="Account"
            entityId={account.id}
            notes={accountNotes}
            onAddNote={onAddNote}
            onDeleteNote={onDeleteNote}
            canWrite={canWrite}
          />
        </div>
      </div>
    </div>
  );
};
