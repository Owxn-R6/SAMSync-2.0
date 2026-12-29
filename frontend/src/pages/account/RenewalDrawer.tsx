import { HelpTip } from '../../components/HelpTip';
import React, { useEffect, useState } from 'react';
import { Save, X } from 'lucide-react';
import { fetchWithFallback } from '../../api/client';
import { useRole } from '../../auth/RoleContext';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { PersonPicker } from '../../components/PersonPicker';
import { selectOptions } from '../../data/accountFieldOptions';
import { useOptionLists } from '../../data/optionLists';
import { AccountProduct, AccountRenewal, RENEWAL_ANSWERS, RENEWAL_OUTCOMES, RenewalOutcome, ServiceOption } from '../../types';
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
  const { renewals } = useSamSyncData();
  const lists = useOptionLists();
  const { role, can } = useRole();
  const [services, setServices] = useState<ServiceOption[]>([]);
  useEffect(() => {
    let live = true;
    fetchWithFallback<ServiceOption[]>('/renewals/services', role, [])
      .then((res) => live && setServices(res.data))
      .catch(() => {}); // the rest of the form still works
    return () => {
      live = false;
    };
  }, [role]);
  return (
    <div className="overlay" data-dismiss onClick={onClose}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>
            {renewals.some((r) => r.id === editingRenewal.id)
              ? 'Edit Customer Renewal'
              : 'New Customer Renewal'}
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
                <div className="label-row"><label htmlFor="acc-end-date">End Date</label><HelpTip field="contractEnd" /></div>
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
              {can('consultancy:finance') && (
                <div className="form-group">
                  <div className="label-row"><label htmlFor="ren-value">Renewal Value (£)</label><HelpTip field="renewalValue" /></div>
                  <input
                    id="ren-value"
                    className="input"
                    type="number"
                    min={0}
                    step="0.01"
                    value={editingRenewal.renewalValue ?? ''}
                    onChange={(e) =>
                      setEditingRenewal({ ...editingRenewal, renewalValue: e.target.value === '' ? null : Number(e.target.value) })
                    }
                  />
                </div>
              )}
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
                <PersonPicker kind="renewals"
                  id="renewal-owner"
                  emptyLabel="No owner"
                  userId={editingRenewal.ownerUserId}
                  name={editingRenewal.ownerName}
                  onChange={(ownerUserId, ownerName) => setEditingRenewal({ ...editingRenewal, ownerUserId, ownerName })}
                />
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
              <div className="form-group full">
                <label htmlFor="renewal-service">Service they bought</label>
                <Combobox
                  id="renewal-service"
                  className="input"
                  value={editingRenewal.serviceId ?? ''}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, serviceId: e.target.value })}
                >
                  <option value="">Not recorded</option>
                  {editingRenewal.serviceId && !services.some((s) => s.id === editingRenewal.serviceId) && (
                    <option value={editingRenewal.serviceId}>As recorded</option>
                  )}
                  {services.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="renewal-told">Told it's ending on</label>
                <input
                  id="renewal-told"
                  type="date"
                  className="input"
                  value={editingRenewal.toldOn ?? ''}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, toldOn: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label htmlFor="renewal-answer">Their answer</label>
                <Combobox
                  id="renewal-answer"
                  className="input"
                  value={editingRenewal.answer ?? ''}
                  onChange={(e) => setEditingRenewal({ ...editingRenewal, answer: e.target.value as AccountRenewal['answer'] })}
                >
                  <option value="">No answer yet</option>
                  {RENEWAL_ANSWERS.map((a) => (
                    <option key={a}>{a}</option>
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
