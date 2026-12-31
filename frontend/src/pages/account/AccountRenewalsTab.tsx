import { CalendarClock, Pencil, Plus } from 'lucide-react';
import { CommentThread } from '../../components/CommentThread';
import { RiskSignals } from '../../components/RiskSignals';
import { useRiskFactors } from '../../components/useRiskFactors';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { AccountProduct, AccountRenewal } from '../../types';
import { formatDate, localDate } from '../../utils/localDate';
import { decisionLabel, pounds } from '../../utils/renewals';
import { useRenewalForecast } from '../../components/useRenewalForecast';
import { AccountTab, OUTCOME_BADGE } from './accountTables';

interface Props {
  accountId: string;
  renewals: AccountRenewal[];
  products: AccountProduct[];
  canWrite: boolean;
  onNew: () => void;
  onEdit: (renewal: AccountRenewal) => void;
  onOpenTab: (tab: AccountTab) => void;
}

/** Renewals, each with its per-product license allocations and follow-ups. */
export function AccountRenewalsTab({ accountId, renewals, products, canWrite, onNew, onEdit, onOpenTab }: Props) {
  const { notes, addNote, deleteNote } = useSamSyncData();
  // Issue #549: value at risk by ORBIT's band, for finance roles only (null for the rest)
  const forecast = useRenewalForecast(accountId);
  const risk = useRiskFactors(accountId, renewals);
  return (
    <div className="card">
      <div className="card-header">
        <h3>Customer Renewals &amp; Per-Product License Allocations</h3>
        {canWrite && (
          <button className="btn btn-primary" onClick={onNew}>
            <Plus size={14} /> New Customer Renewal
          </button>
        )}
      </div>
      <div className="card-body">
        {renewals.length === 0 ? (
          <div className="alert-info">
            <CalendarClock size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
            No renewals recorded for this customer yet.
          </div>
        ) : (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            {renewals.map((ren) => (
              <div
                key={ren.id}
                className="card"
                style={{
                  marginBottom: 0,
                  borderColor: ren.expired ? 'rgba(220, 38, 38, 0.45)' : 'var(--border)',
                }}
              >
                <div className="card-body">
                  <div
                    style={{
                      display: 'flex',
                      justifyContent: 'space-between',
                      alignItems: 'center',
                      flexWrap: 'wrap',
                      gap: 8,
                      marginBottom: 8,
                    }}
                  >
                    <div>
                      {ren.dealLength && (
                        <>
                          <strong style={{ fontSize: 15 }}>
                            {ren.dealLength} ({ren.billingSchedule})
                          </strong>{' '}
                          &bull;{' '}
                        </>
                      )}
                      {formatDate(ren.startDate)} &rarr; {formatDate(ren.endDate)}
                    </div>
                    <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                      <span className="badge badge-blue">
                        {ren.licenseCount.toLocaleString()} Total Licenses
                      </span>
                      <span className={`badge ${ren.expired ? 'badge-red' : 'badge-green'}`}>
                        {ren.expired ? 'Expired' : 'Active'}
                      </span>
                      {ren.noticeServed && <span className="badge badge-amber">Notice Served</span>}
                      {canWrite && (
                        <button
                          className="btn"
                          style={{ padding: '4px 9px', fontSize: 12 }}
                          onClick={() => onEdit({ ...ren })}
                        >
                          <Pencil size={12} /> Edit
                        </button>
                      )}
                    </div>
                  </div>
                  {ren.note && (
                    <div style={{ fontSize: 12.5, color: 'var(--muted)', marginBottom: 8 }}>
                      {ren.note}
                    </div>
                  )}
                  <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center', fontSize: 12.5, marginBottom: 8 }}>
                    <span className={`badge ${OUTCOME_BADGE[ren.outcome ?? 'Open']}`}>{ren.outcome ?? 'Open'}</span>
                    {ren.decideBy && !ren.expired && (
                      <span>
                        Must decide by{' '}
                        <span className={!ren.answer && ren.decideBy < localDate() ? 'badge badge-red' : 'mono-id'}>{formatDate(ren.decideBy)}</span>
                      </span>
                    )}
                    {decisionLabel(ren, localDate()) && <span className="badge badge-gray">{decisionLabel(ren, localDate())}</span>}
                    {ren.answer && <span>They said: {ren.answer}</span>}
                    {ren.renewalValue != null && <span>Value: {pounds(ren.renewalValue)}</span>}
                    {forecast?.rows
                      .filter((f) => f.renewalId === ren.id && f.value !== null)
                      .map((f) => (
                        <span key={f.renewalId}>
                          At risk: <strong>{pounds(f.atRisk)}</strong>{' '}
                          <span style={{ color: 'var(--muted)' }}>
                            ({f.basis === 'band' ? `ORBIT ${f.band}, ${Math.round(f.weight * 100)}% expected` : f.basis === 'yes' ? 'renewing' : 'leaving'})
                          </span>
                        </span>
                      ))}
                    <span>Owner: {ren.ownerName || 'none'}</span>
                    {ren.nextAction && (
                      <span>
                        Next: {ren.nextAction}
                        {ren.nextActionDue && (
                          <>
                            {' '}by{' '}
                            <span className={ren.nextActionDue < localDate() ? 'badge badge-red' : 'mono-id'}>
                              {formatDate(ren.nextActionDue)}
                            </span>
                          </>
                        )}
                      </span>
                    )}
                  </div>
                  {!ren.expired && ren.outcome !== 'Renewed' && ren.outcome !== 'Lost' && (
                    <RiskSignals factors={risk.factors} canWrite={canWrite} onOpenTab={onOpenTab} onKnown={risk.markKnown} />
                  )}
                  <details style={{ marginBottom: 8 }}>
                    <summary style={{ cursor: 'pointer', fontSize: 12.5 }}>
                      Follow-ups ({notes.filter((n) => n.entityType === 'Renewal' && n.entityId === ren.id).length})
                    </summary>
                    <CommentThread
                      entityType="Renewal"
                      entityId={ren.id}
                      notes={notes.filter((n) => n.entityType === 'Renewal' && n.entityId === ren.id)}
                      onAddNote={addNote}
                      onDeleteNote={deleteNote}
                      canWrite={canWrite}
                    />
                  </details>
                  <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                    {ren.applicableProductIds.length === 0 ? (
                      <span style={{ fontSize: 12, color: 'var(--muted)' }}>
                        No specific products linked to this renewal.
                      </span>
                    ) : (
                      ren.applicableProductIds.map((pid) => {
                        const prod = products.find((p) => p.id === pid);
                        const alloc = ren.productAllocations.find((a) => a.productId === pid);
                        if (!prod) return null;
                        return (
                          <span key={pid} className="badge badge-blue">
                            {prod.productName} &bull;{' '}
                            {(alloc?.licenseCount ?? ren.licenseCount).toLocaleString()} lic
                          </span>
                        );
                      })
                    )}
                  </div>
                </div>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
