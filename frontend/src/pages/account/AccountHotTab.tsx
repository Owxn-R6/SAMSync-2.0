import { Link } from 'react-router-dom';
import { HotHistoryTable } from '../../components/HotHistoryTable';
import { HOT_LEVELS, hotLevelBadgeClass, selectOptions } from '../../data/accountFieldOptions';
import { daysBetween, MAX_HOT_TEXT_LENGTH } from '../../data/hotCustomers';
import { Account, HotCustomerPeriod } from '../../types';
import { localDate } from '../../utils/localDate';
import { Combobox } from '../../components/Combobox';

interface Props {
  account: Account;
  draft: Account;
  patch: (fields: Partial<Account>) => void;
  canWrite: boolean;
  hotHistory: HotCustomerPeriod[];
}

/** Why the customer is HOT now, and every time they have been. */
export function AccountHotTab({ account, draft, patch, canWrite, hotHistory }: Props) {
  return (
    <div className="card">
      <div className="card-header">
        <h3>HOT</h3>
        <Link to="/hot" className="table-link" style={{ fontSize: 13 }}>
          All HOT customers
        </Link>
      </div>
      <div className="card-body">
        {draft.isHotCustomer ? (
          <div className="form-grid">
            <div className="form-group">
              <label htmlFor="acc-hot-level">HOT Escalation Level</label>
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <Combobox
                  id="acc-hot-level"
                  className="select"
                  disabled={!canWrite}
                  value={draft.hotEscalationLevel ?? ''}
                  onChange={(e) => patch({ hotEscalationLevel: e.target.value || undefined })}
                >
                  <option value="">Select a level</option>
                  {selectOptions(HOT_LEVELS, draft.hotEscalationLevel).map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.label}
                    </option>
                  ))}
                </Combobox>
                {draft.hotEscalationLevel && (
                  <span className={`badge ${hotLevelBadgeClass(draft.hotEscalationLevel)}`} data-testid="hot-level-badge">
                    {draft.hotEscalationLevel}
                  </span>
                )}
              </div>
            </div>
            <div className="form-group">
              <label htmlFor="acc-hot-since">HOT Since</label>
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <input
                  id="acc-hot-since"
                  type="date"
                  className="input"
                  disabled={!canWrite || !account.isHotCustomer}
                  max={localDate()}
                  value={draft.hotSince?.slice(0, 10) ?? ''}
                  onChange={(e) => e.target.value && patch({ hotSince: e.target.value })}
                />
                <span style={{ fontSize: 12.5, color: 'var(--muted)', whiteSpace: 'nowrap' }}>
                  {!account.isHotCustomer
                    ? 'Set when saved'
                    : daysBetween(draft.hotSince, null) === null
                      ? 'Not recorded'
                      : `${daysBetween(draft.hotSince, null)} days`}
                </span>
              </div>
            </div>
            <div className="form-group full">
              <label htmlFor="acc-hot-reason">Why is this customer HOT?</label>
              <textarea
                id="acc-hot-reason"
                className="input"
                rows={2}
                disabled={!canWrite}
                maxLength={MAX_HOT_TEXT_LENGTH}
                value={draft.hotReason ?? ''}
                onChange={(e) => patch({ hotReason: e.target.value })}
                placeholder="No reason recorded"
              />
            </div>
          </div>
        ) : (
          <p className="page-desc" style={{ marginTop: 0 }}>
            Not HOT now. Earlier HOT spells are below.
          </p>
        )}
        <h4>HOT history</h4>
        <HotHistoryTable history={hotHistory} />
      </div>
    </div>
  );
}
