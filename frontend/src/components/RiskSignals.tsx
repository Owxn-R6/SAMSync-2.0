import React, { useState } from 'react';
import { useToast } from '../context/ToastContext';
import type { AccountTab } from '../pages/account/accountTables';
import { showThem } from '../utils/drill';
import { RecordsButton } from './DrillThrough';
import type { RiskFactor } from './useRiskFactors';

// Renewal and churn risk signals (issue #682): plain factors with their records, no score. Worked out by the API (RiskSignals.cs).

const RECORDS: Record<string, string> = {
  caseSpike: 'See their cases',
  noActivity: 'See the timeline',
  championQuiet: 'See their contacts',
  licenceShortfall: 'See the licence position',
  lowSurvey: 'See the survey answers',
  scoreFalling: "See ORBIT's score",
};

interface Props {
  factors: RiskFactor[];
  canWrite: boolean;
  onOpenTab: (tab: AccountTab) => void;
  onKnown: (factor: string, reason: string) => Promise<void>;
}

export const RiskSignals: React.FC<Props> = ({ factors, canWrite, onOpenTab, onKnown }) => {
  const { showToast } = useToast();
  const [open, setOpen] = useState<string>();
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  if (factors.length === 0) return null;

  const save = async (e: React.FormEvent, factor: string) => {
    e.preventDefault();
    if (busy || !reason.trim()) return;
    setBusy(true);
    try {
      await onKnown(factor, reason.trim());
      setOpen(undefined);
      showToast('Marked as known');
    } catch (err) {
      showToast(err instanceof Error ? err.message : "It wasn't saved.", 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <section aria-label="Risk signals" style={{ marginBottom: 8, fontSize: 12.5 }}>
      <strong>Risk signals</strong>
      <ul style={{ margin: '4px 0 0', paddingLeft: 18 }}>
        {factors.map((f) => (
          <li key={f.key} style={{ marginBottom: 4 }}>
            <span style={{ marginRight: 8 }}>{f.label}</span>
            {f.cases ? (
              <RecordsButton
                what="cases this month"
                count={f.cases.length}
                label={showThem(f.cases.length, 'cases this month')}
                records={() => f.cases!.map((c) => ({ id: c.id, label: `${c.caseNumber}: ${c.shortDescription}`, to: `/cases/${c.id}` }))}
              >
                {RECORDS[f.key]}
              </RecordsButton>
            ) : (
              <button type="button" className="btn" style={{ padding: '1px 8px', fontSize: 12 }} onClick={() => onOpenTab(f.tab)}>{RECORDS[f.key] ?? 'See the records'}</button>
            )}{' '}
            {canWrite && open !== f.key && (
              <button type="button" className="btn" style={{ padding: '1px 8px', fontSize: 12 }} aria-label={`Mark as known: ${f.label}`} onClick={() => { setOpen(f.key); setReason(''); }}>
                Mark as known
              </button>
            )}
            {open === f.key && (
              <form onSubmit={(e) => void save(e, f.key)} style={{ display: 'flex', gap: 6, flexWrap: 'wrap', marginTop: 4 }}>
                <input className="input" aria-label={`Why is this known? ${f.label}`} placeholder="Why is this known?" maxLength={500} required autoFocus value={reason} onChange={(e) => setReason(e.target.value)} style={{ flex: '1 1 220px' }} />
                <button type="submit" className="btn btn-primary" disabled={busy || !reason.trim()}>Save</button>
                <button type="button" className="btn" onClick={() => setOpen(undefined)}>Cancel</button>
              </form>
            )}
          </li>
        ))}
      </ul>
    </section>
  );
};
