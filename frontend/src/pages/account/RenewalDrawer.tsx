import React from 'react';
import { Save, X } from 'lucide-react';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { selectOptions } from '../../data/accountFieldOptions';
import { useOptionLists } from '../../data/optionLists';
import { AccountProduct, AccountRenewal, RENEWAL_OUTCOMES, RenewalOutcome } from '../../types';
import { setProductAllocationCount, toggleProductAllocation } from './renewalEditing';
import { Combobox } from '../../components/Combobox';

interface Props {
  renewal: AccountRenewal;
  onChange: (renewal: AccountRenewal) => void;
  /** The account's products, which the renewal can cover. */
  products: AccountProduct[];
  onSubmit: (e: React.FormEvent) => void;
  onClose: () => void;
}

/** Slide-over drawer to add or edit a renewal and its per-product license allocations. */
export function RenewalDrawer({ renewal: editingRenewal, onChange: setEditingRenewal, products, onSubmit, onClose }: Props) {
  const { renewals, users } = useSamSyncData();
  const lists = useOptionLists();
  return (
    <div className="overlay" data-dismiss onClick={onClose}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>
            {renewals.some((r) => r.id === editingRenewal.id)
              ? 'Edit Account Renewal'
              : 'New Account Renewal'}
          </h3>
          <button className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={onSubmit} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            <div className="form-grid" style={{ marginBottom: 14 }}>
              <div className="form-group">
                <label htmlFor="acc-deal-length">Deal Length</label>
                <Combobox id="acc-deal-length"
                  className="select"
                  value={editingRenewal.dealLength}
                  onChange={(e) =>
                    setEditingRenewal({ ...editingRenewal, dealLength: e.target.value })
                  }
                >
                  <option value="1 Year">1 Year</option>
                  <option value="2 Year">2 Year</option>
                  <option value="3 Year">3 Year</option>
                  <option value="4 Year">4 Year</option>
                  <option value="5 Year">5 Year</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="ren-billing-schedule">Billing Schedule</label>
                <Combobox
                  id="ren-billing-schedule"
                  className="select"
                  value={editingRenewal.billingSchedule}
                  onChange={(e) =>
                    setEditingRenewal({ ...editingRenewal, billingSchedule: e.target.value })
                  }
                >
                  {selectOptions(lists.BillingSchedule, editingRenewal.billingSchedule).map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.label}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="acc-start-date">Start Date</label>
                <input id="acc-start-date"
                  className="input"
                  type="date"
                  required
                  value={editingRenewal.startDate}
                  onChange={(e) =>
                    setEditingRenewal({ ...editingRenewal, startDate: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="acc-end-date">End Date</label>
                <input id="acc-end-date"
                  className="input"
                  type="date"
                  required
                  value={editingRenewal.endDate}
                  onChange={(e) =>
                    setEditingRenewal({ ...editingRenewal, endDate: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="acc-total-license-count">Total License Count</label>
                <input id="acc-total-license-count"
                  className="input"
                  type="number"
                  required
                  value={editingRenewal.licenseCount}
                  onChange={(e) =>
                    setEditingRenewal({
                      ...editingRenewal,
                      licenseCount: Number(e.target.value),
                    })
                  }
                />
              </div>
              <div className="form-group" style={{ justifyContent: 'flex-end' }}>
                <div style={{ display: 'flex', gap: 14 }}>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={editingRenewal.noticeServed}
                      onChange={(e) =>
                        setEditingRenewal({
                          ...editingRenewal,
                          noticeServed: e.target.checked,
                        })
                      }
                    />
                    Notice Served
                  </label>
                  <label style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={editingRenewal.expired}
                      onChange={(e) =>
                        setEditingRenewal({ ...editingRenewal, expired: e.target.checked })
                      }
                    />
                    Expired
                  </label>
                </div>
              </div>
              <div className="form-group full">
                <label htmlFor="acc-notes">Notes</label>
                <input id="acc-notes"
                  className="input"
                  value={editingRenewal.note}
                  onChange={(e) =>
                    setEditingRenewal({ ...editingRenewal, note: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="renewal-owner">Owner</label>
                <Combobox
                  id="renewal-owner"
                  className="input"
                  value={editingRenewal.ownerUserId ?? ''}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, ownerUserId: e.target.value })}
                >
                  <option value="">No owner</option>
                  {users.map((u) => (
                    <option key={u.id} value={u.id}>
                      {u.fullName}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="renewal-outcome">Outcome</label>
                <Combobox
                  id="renewal-outcome"
                  className="input"
                  value={editingRenewal.outcome ?? 'Open'}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, outcome: e.target.value as RenewalOutcome })}
                >
                  {RENEWAL_OUTCOMES.map((o) => (
                    <option key={o}>{o}</option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="renewal-next-action">Next action</label>
                <input
                  id="renewal-next-action"
                  className="input"
                  maxLength={500}
                  value={editingRenewal.nextAction ?? ''}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, nextAction: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="renewal-next-action-due">Next action due</label>
                <input
                  id="renewal-next-action-due"
                  type="date"
                  className="input"
                  value={editingRenewal.nextActionDue ?? ''}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, nextActionDue: e.target.value })}
                />
              </div>
            </div>

            <h4 style={{ margin: '12px 0 8px' }}>Applicable Products &amp; License Allocation</h4>
            {products.length === 0 ? (
              <p className="page-desc">Add products on the Products tab first to link them.</p>
            ) : (
              <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                {products.map((prod) => {
                  const checked = editingRenewal.applicableProductIds.includes(prod.id);
                  const alloc = editingRenewal.productAllocations.find(
                    (a) => a.productId === prod.id
                  );
                  return (
                    <div key={prod.id} className="toggle-item">
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8, cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => setEditingRenewal(toggleProductAllocation(editingRenewal, prod.id))}
                        />
                        <span style={{ fontWeight: 600 }}>{prod.productName}</span>
                      </label>
                      {checked && (
                        <input aria-label={`Licence count for ${prod.productName}`}
                          className="input"
                          style={{ width: 120 }}
                          type="number"
                          value={alloc?.licenseCount ?? editingRenewal.licenseCount}
                          onChange={(e) =>
                            setEditingRenewal(setProductAllocationCount(editingRenewal, prod.id, Number(e.target.value)))
                          }
                          title="Licenses covered for this product"
                        />
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </div>

          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary">
              <Save size={14} /> Save Renewal
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
