import React, { useEffect, useState } from 'react';
import { Building2, CalendarClock, Flame, Pencil, Plus, Save, Search, X } from 'lucide-react';
import { fetchWithFallback, postWithFallback, putWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { CommentThread } from '../components/CommentThread';
import {
  mockAccountProducts,
  mockAccounts,
  mockDocuments,
  mockNotes,
  mockProjects,
  mockRenewals,
} from '../data/mockData';
import { Account, AccountProduct, AccountRenewal, TimelineNote } from '../types';

type DetailTab = 'summary' | 'products' | 'renewals' | 'consultancy' | 'hot' | 'documents' | 'comments';

export const AccountsPage: React.FC = () => {
  const { role, can } = useRole();
  const [accounts, setAccounts] = useState<Account[]>(mockAccounts);
  const [products, setProducts] = useState<AccountProduct[]>(mockAccountProducts);
  const [renewals, setRenewals] = useState<AccountRenewal[]>(mockRenewals);
  const [notes, setNotes] = useState<TimelineNote[]>(mockNotes);

  const [search, setSearch] = useState('');
  const [platformFilter, setPlatformFilter] = useState('All');
  const [selected, setSelected] = useState<Account | null>(null);
  const [detailTab, setDetailTab] = useState<DetailTab>('summary');
  const [editingAccount, setEditingAccount] = useState(false);
  const [draftAccount, setDraftAccount] = useState<Account | null>(null);

  const [showCreate, setShowCreate] = useState(false);
  const [newName, setNewName] = useState('');
  const [newType, setNewType] = useState<Account['customerType']>('Platform');
  const [newPlatform, setNewPlatform] = useState('Snow License Manager');
  const [newLocation, setNewLocation] = useState('Softcat Hosted (UK South)');
  const [newDevices, setNewDevices] = useState(1000);
  const [newHot, setNewHot] = useState(false);

  // Renewal editor state
  const [editingRenewal, setEditingRenewal] = useState<AccountRenewal | null>(null);

  useEffect(() => {
    fetchWithFallback<Account[]>('/accounts', role, mockAccounts).then((r) => setAccounts(r.data));
    fetchWithFallback<AccountRenewal[]>('/renewals', role, mockRenewals).then((r) =>
      setRenewals(r.data)
    );
    fetchWithFallback<TimelineNote[]>('/notes?entityType=Account', role, mockNotes).then((r) => {
      if (r.fromApi) setNotes(r.data);
    });
  }, [role]);

  const platforms = ['All', ...Array.from(new Set(accounts.map((a) => a.platform)))];

  const filtered = accounts.filter((a) => {
    const matchesSearch =
      a.name.toLowerCase().includes(search.toLowerCase()) ||
      (a.serviceNowId ?? '').toLowerCase().includes(search.toLowerCase());
    const matchesPlatform = platformFilter === 'All' || a.platform === platformFilter;
    return matchesSearch && matchesPlatform;
  });

  const handleOpenAccount = (acc: Account) => {
    setSelected(acc);
    setDraftAccount({ ...acc });
    setEditingAccount(false);
    setEditingRenewal(null);
    setDetailTab('summary');
  };

  const handleSaveAccount = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draftAccount) return;

    const res = await putWithFallback<Account, Account>(
      `/accounts/${draftAccount.id}`,
      role,
      draftAccount,
      () => draftAccount
    );
    setAccounts((prev) => prev.map((a) => (a.id === res.data.id ? res.data : a)));
    setSelected(res.data);
    setDraftAccount({ ...res.data });
    setEditingAccount(false);
    if (!res.data.isHotCustomer && detailTab === 'hot') {
      setDetailTab('summary');
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newName.trim()) return;

    const payload: Account = {
      id: `acc-${Date.now()}`,
      name: newName.trim(),
      customerType: newType,
      platform: newPlatform,
      platformLocation: newLocation,
      isManagedService: newType !== 'Consultancy only',
      managedServiceType: newType === 'Consultancy only' ? undefined : 'SAM Tier 1',
      deviceCount: Number(newDevices) || 0,
      isHotCustomer: newHot,
      hotEscalationLevel: newHot ? 'Priority Escalation' : undefined,
      samSupportOwner: 'Samira Patel',
      intelligenceAnalyst: 'Hannah Wright',
      itxmSpecialist: 'Daniel Cho',
      accountManager: 'Claire Bennett',
      billingSchedule: 'Annual',
      vendors: 'Microsoft',
    };

    const res = await postWithFallback<Account, Account>('/accounts', role, payload, () => payload);
    setAccounts((prev) => [res.data, ...prev]);
    setNewName('');
    setNewHot(false);
    setShowCreate(false);
  };

  const startNewRenewal = (acc: Account) => {
    const today = new Date().toISOString().slice(0, 10);
    setEditingRenewal({
      id: `ren-${Date.now()}`,
      accountId: acc.id,
      accountName: acc.name,
      billingSchedule: acc.billingSchedule || 'Annual',
      dealLength: '1 Year',
      startDate: today,
      endDate: today,
      licenseCount: acc.deviceCount,
      expired: false,
      noticeServed: false,
      note: '',
      applicableProductIds: [],
    });
  };

  const toggleProductOnRenewal = (productId: string) => {
    if (!editingRenewal) return;
    const exists = editingRenewal.applicableProductIds.includes(productId);
    setEditingRenewal({
      ...editingRenewal,
      applicableProductIds: exists
        ? editingRenewal.applicableProductIds.filter((id) => id !== productId)
        : [...editingRenewal.applicableProductIds, productId],
    });
  };

  const handleSaveRenewal = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingRenewal || !selected) return;

    const exists = renewals.some((r) => r.id === editingRenewal.id);
    const saved = exists
      ? (
          await putWithFallback<AccountRenewal, AccountRenewal>(
            `/renewals/${editingRenewal.id}`,
            role,
            editingRenewal,
            () => editingRenewal
          )
        ).data
      : (
          await postWithFallback<AccountRenewal, AccountRenewal>(
            '/renewals',
            role,
            editingRenewal,
            () => editingRenewal
          )
        ).data;

    setRenewals((prev) =>
      exists ? prev.map((r) => (r.id === saved.id ? saved : r)) : [saved, ...prev]
    );

    // Sync product -> renewal links so Products tab reflects applicable renewal
    setProducts((prev) =>
      prev.map((p) => {
        if (p.accountId !== selected.id) return p;
        if (saved.applicableProductIds.includes(p.id)) {
          return { ...p, renewalId: saved.id };
        }
        if (p.renewalId === saved.id) {
          return { ...p, renewalId: undefined };
        }
        return p;
      })
    );

    setEditingRenewal(null);
  };

  const handleAddNote = async (note: TimelineNote) => {
    const res = await postWithFallback<TimelineNote, TimelineNote>(
      '/notes',
      role,
      note,
      () => note
    );
    setNotes((prev) => [res.data, ...prev]);
  };

  const handleDeleteNote = (noteId: string) => {
    setNotes((prev) => prev.filter((n) => n.id !== noteId));
  };

  const accountProducts = selected ? products.filter((p) => p.accountId === selected.id) : [];
  const accountRenewals = selected ? renewals.filter((r) => r.accountId === selected.id) : [];
  const accountNotes = selected
    ? notes.filter((n) => n.entityType === 'Account' && n.entityId === selected.id)
    : [];

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Accounts (CRM Core)</h2>
          <p className="page-desc">
            Editable CRM accounts with linked <code>oh_AccountRenewals</code> &amp; <code>oh_AccountProducts</code>, conditional HOT tab, and timeline comments/attachments.
          </p>
        </div>
        <button
          className="btn btn-primary"
          disabled={!can('accounts:write')}
          title={can('accounts:write') ? 'Create new customer account' : 'Read-only for current role'}
          onClick={() => setShowCreate(true)}
        >
          <Plus size={15} /> New Account
        </button>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Total Accounts</div>
          <div className="kpi-value">{accounts.length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Managed Service</div>
          <div className="kpi-value">{accounts.filter((a) => a.isManagedService).length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">HOT Customers</div>
          <div className="kpi-value">{accounts.filter((a) => a.isHotCustomer).length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Tracked Renewals</div>
          <div className="kpi-value">{renewals.length}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={15} />
                <input
                  className="input"
                  placeholder="Search account or ServiceNow ID..."
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <select
                className="select"
                value={platformFilter}
                onChange={(e) => setPlatformFilter(e.target.value)}
              >
                {platforms.map((p) => (
                  <option key={p} value={p}>
                    Platform: {p}
                  </option>
                ))}
              </select>
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {filtered.length} of {accounts.length} accounts
            </span>
          </div>

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Account Name</th>
                  <th>Type</th>
                  <th>Platform</th>
                  <th>Managed Service</th>
                  <th>Devices</th>
                  <th>Renewal Date</th>
                  <th>HOT</th>
                  <th>SAM Support Owner</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((acc) => (
                  <tr key={acc.id} className="clickable" onClick={() => handleOpenAccount(acc)}>
                    <td>
                      <div style={{ fontWeight: 600, color: 'var(--navy)' }}>{acc.name}</div>
                      <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                        {acc.serviceNowId ?? 'Unmapped SN ID'}
                      </div>
                    </td>
                    <td>
                      <span className="badge badge-blue">{acc.customerType}</span>
                    </td>
                    <td>{acc.platform}</td>
                    <td>
                      {acc.isManagedService ? (
                        <span className="badge badge-green">{acc.managedServiceType ?? 'Yes'}</span>
                      ) : (
                        <span className="badge badge-gray">No</span>
                      )}
                    </td>
                    <td>{acc.deviceCount.toLocaleString()}</td>
                    <td>{acc.renewalDate ?? '—'}</td>
                    <td>
                      {acc.isHotCustomer ? (
                        <span className="badge badge-red">
                          <Flame size={12} /> HOT
                        </span>
                      ) : (
                        <span className="badge badge-gray">Normal</span>
                      )}
                    </td>
                    <td>{acc.samSupportOwner}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      {selected && (
        <div className="overlay" onClick={() => setSelected(null)}>
          <div className="drawer" style={{ width: 'min(820px, 96vw)' }} onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <Building2 size={18} />
                <h3>{selected.name}</h3>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                {can('accounts:write') && detailTab === 'summary' && !editingAccount && (
                  <button
                    className="btn"
                    style={{ padding: '4px 10px', fontSize: 12 }}
                    onClick={() => {
                      setDraftAccount({ ...selected });
                      setEditingAccount(true);
                    }}
                  >
                    <Pencil size={13} /> Edit Account
                  </button>
                )}
                <button className="btn-icon" onClick={() => setSelected(null)}>
                  <X size={18} />
                </button>
              </div>
            </div>

            <div className="drawer-body">
              <div className="tabs" style={{ flexWrap: 'wrap' }}>
                <button
                  className={`tab-btn ${detailTab === 'summary' ? 'active' : ''}`}
                  onClick={() => setDetailTab('summary')}
                >
                  Summary
                </button>
                <button
                  className={`tab-btn ${detailTab === 'renewals' ? 'active' : ''}`}
                  onClick={() => setDetailTab('renewals')}
                >
                  Renewals ({accountRenewals.length})
                </button>
                <button
                  className={`tab-btn ${detailTab === 'products' ? 'active' : ''}`}
                  onClick={() => setDetailTab('products')}
                >
                  Products ({accountProducts.length})
                </button>
                <button
                  className={`tab-btn ${detailTab === 'consultancy' ? 'active' : ''}`}
                  onClick={() => setDetailTab('consultancy')}
                >
                  Consultancy
                </button>
                {selected.isHotCustomer && (
                  <button
                    className={`tab-btn ${detailTab === 'hot' ? 'active' : ''}`}
                    onClick={() => setDetailTab('hot')}
                  >
                    HOT Customer
                  </button>
                )}
                <button
                  className={`tab-btn ${detailTab === 'documents' ? 'active' : ''}`}
                  onClick={() => setDetailTab('documents')}
                >
                  Documents
                </button>
                <button
                  className={`tab-btn ${detailTab === 'comments' ? 'active' : ''}`}
                  onClick={() => setDetailTab('comments')}
                >
                  Comments &amp; Files ({accountNotes.length})
                </button>
              </div>

              {detailTab === 'summary' && !editingAccount && (
                <div className="detail-grid">
                  <div className="detail-field">
                    <div className="lbl">Customer Type</div>
                    <div className="val">{selected.customerType}</div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">Platform &amp; Location</div>
                    <div className="val">
                      {selected.platform} ({selected.platformLocation})
                    </div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">Managed Service Tier</div>
                    <div className="val">
                      {selected.isManagedService ? selected.managedServiceType ?? 'Active' : 'None'}
                    </div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">Device Count</div>
                    <div className="val">{selected.deviceCount.toLocaleString()}</div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">Billing / Next Renewal</div>
                    <div className="val">
                      {selected.billingSchedule} &bull; {selected.renewalDate ?? 'N/A'}
                    </div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">ServiceNow Account ID</div>
                    <div className="val">{selected.serviceNowId ?? 'Unmapped'}</div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">SAM Support Owner / Intelligence Analyst</div>
                    <div className="val">
                      {selected.samSupportOwner} / {selected.intelligenceAnalyst}
                    </div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">ITXM Specialist / Account Manager</div>
                    <div className="val">
                      {selected.itxmSpecialist} / {selected.accountManager}
                    </div>
                  </div>
                  <div className="detail-field" style={{ gridColumn: '1 / -1' }}>
                    <div className="lbl">Tracked Vendors</div>
                    <div className="val">{selected.vendors}</div>
                  </div>
                </div>
              )}

              {detailTab === 'summary' && editingAccount && draftAccount && (
                <form onSubmit={handleSaveAccount}>
                  <div className="form-grid">
                    <div className="form-group full">
                      <label>Account Name *</label>
                      <input
                        className="input"
                        required
                        value={draftAccount.name}
                        onChange={(e) => setDraftAccount({ ...draftAccount, name: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label>Customer Type</label>
                      <select
                        className="select"
                        value={draftAccount.customerType}
                        onChange={(e) =>
                          setDraftAccount({
                            ...draftAccount,
                            customerType: e.target.value as Account['customerType'],
                          })
                        }
                      >
                        <option value="Platform">Platform</option>
                        <option value="Intelligence">Intelligence</option>
                        <option value="Consultancy only">Consultancy only</option>
                      </select>
                    </div>
                    <div className="form-group">
                      <label>Platform</label>
                      <input
                        className="input"
                        value={draftAccount.platform}
                        onChange={(e) => setDraftAccount({ ...draftAccount, platform: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label>Platform Location</label>
                      <input
                        className="input"
                        value={draftAccount.platformLocation}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, platformLocation: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Device Count</label>
                      <input
                        className="input"
                        type="number"
                        value={draftAccount.deviceCount}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, deviceCount: Number(e.target.value) })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Billing Schedule</label>
                      <input
                        className="input"
                        value={draftAccount.billingSchedule}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, billingSchedule: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Renewal Date</label>
                      <input
                        className="input"
                        type="date"
                        value={draftAccount.renewalDate ?? ''}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, renewalDate: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Managed Service Tier</label>
                      <input
                        className="input"
                        value={draftAccount.managedServiceType ?? ''}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, managedServiceType: e.target.value })
                        }
                        placeholder="e.g. SAM Tier 1"
                      />
                    </div>
                    <div className="form-group">
                      <label>ServiceNow ID</label>
                      <input
                        className="input"
                        value={draftAccount.serviceNowId ?? ''}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, serviceNowId: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>SAM Support Owner</label>
                      <input
                        className="input"
                        value={draftAccount.samSupportOwner}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, samSupportOwner: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Intelligence Analyst</label>
                      <input
                        className="input"
                        value={draftAccount.intelligenceAnalyst}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, intelligenceAnalyst: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>ITXM Specialist</label>
                      <input
                        className="input"
                        value={draftAccount.itxmSpecialist}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, itxmSpecialist: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Account Manager</label>
                      <input
                        className="input"
                        value={draftAccount.accountManager}
                        onChange={(e) =>
                          setDraftAccount({ ...draftAccount, accountManager: e.target.value })
                        }
                      />
                    </div>
                    <div className="form-group full">
                      <label>Tracked Vendors</label>
                      <input
                        className="input"
                        value={draftAccount.vendors}
                        onChange={(e) => setDraftAccount({ ...draftAccount, vendors: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <input
                          type="checkbox"
                          checked={draftAccount.isManagedService}
                          onChange={(e) =>
                            setDraftAccount({ ...draftAccount, isManagedService: e.target.checked })
                          }
                        />
                        Managed Service Enabled
                      </label>
                    </div>
                    <div className="form-group">
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <input
                          type="checkbox"
                          checked={draftAccount.isHotCustomer}
                          onChange={(e) =>
                            setDraftAccount({ ...draftAccount, isHotCustomer: e.target.checked })
                          }
                        />
                        HOT Customer Flag
                      </label>
                    </div>
                    {draftAccount.isHotCustomer && (
                      <div className="form-group full">
                        <label>HOT Escalation Level</label>
                        <input
                          className="input"
                          value={draftAccount.hotEscalationLevel ?? ''}
                          onChange={(e) =>
                            setDraftAccount({ ...draftAccount, hotEscalationLevel: e.target.value })
                          }
                        />
                      </div>
                    )}
                  </div>
                  <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 10, marginTop: 16 }}>
                    <button
                      type="button"
                      className="btn"
                      onClick={() => setEditingAccount(false)}
                    >
                      Cancel
                    </button>
                    <button type="submit" className="btn btn-primary">
                      <Save size={14} /> Save Account Changes
                    </button>
                  </div>
                </form>
              )}

              {detailTab === 'renewals' && (
                <div>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 12 }}>
                    <p className="page-desc">
                      Each renewal record defines contract dates, license count, and which customer products apply.
                    </p>
                    {can('accounts:write') && !editingRenewal && (
                      <button className="btn btn-primary" onClick={() => startNewRenewal(selected)}>
                        <Plus size={14} /> Add Renewal
                      </button>
                    )}
                  </div>

                  {editingRenewal && (
                    <form onSubmit={handleSaveRenewal} className="card" style={{ marginBottom: 16 }}>
                      <div className="card-header">
                        <h3>{renewals.some((r) => r.id === editingRenewal.id) ? 'Edit Renewal Record' : 'New Renewal Record'}</h3>
                      </div>
                      <div className="card-body">
                        <div className="form-grid">
                          <div className="form-group">
                            <label>Deal Length</label>
                            <select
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
                            </select>
                          </div>
                          <div className="form-group">
                            <label>Billing Schedule</label>
                            <input
                              className="input"
                              value={editingRenewal.billingSchedule}
                              onChange={(e) =>
                                setEditingRenewal({ ...editingRenewal, billingSchedule: e.target.value })
                              }
                            />
                          </div>
                          <div className="form-group">
                            <label>Start Date</label>
                            <input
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
                            <label>End Date</label>
                            <input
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
                            <label>Licensed Count</label>
                            <input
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
                            <label>Applicable Products Covered by This Renewal</label>
                            {accountProducts.length === 0 ? (
                              <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                                No products recorded for this account yet.
                              </span>
                            ) : (
                              <div className="toggle-grid">
                                {accountProducts.map((prod) => (
                                  <label key={prod.id} className="toggle-item">
                                    <span style={{ fontSize: 12.5, fontWeight: 600 }}>
                                      {prod.productName}
                                    </span>
                                    <input
                                      type="checkbox"
                                      checked={editingRenewal.applicableProductIds.includes(prod.id)}
                                      onChange={() => toggleProductOnRenewal(prod.id)}
                                    />
                                  </label>
                                ))}
                              </div>
                            )}
                          </div>
                          <div className="form-group full">
                            <label>Renewal Notes</label>
                            <input
                              className="input"
                              value={editingRenewal.note}
                              onChange={(e) =>
                                setEditingRenewal({ ...editingRenewal, note: e.target.value })
                              }
                            />
                          </div>
                        </div>
                        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 12 }}>
                          <button
                            type="button"
                            className="btn"
                            onClick={() => setEditingRenewal(null)}
                          >
                            Cancel
                          </button>
                          <button type="submit" className="btn btn-primary">
                            <Save size={14} /> Save Renewal
                          </button>
                        </div>
                      </div>
                    </form>
                  )}

                  {accountRenewals.length === 0 ? (
                    <div className="alert-info">
                      <CalendarClock size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                      No renewal records logged for {selected.name} yet.
                    </div>
                  ) : (
                    <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
                      {accountRenewals.map((ren) => {
                        const covered = accountProducts.filter((p) =>
                          ren.applicableProductIds.includes(p.id)
                        );
                        return (
                          <div
                            key={ren.id}
                            className="card"
                            style={{ marginBottom: 0, borderLeft: `4px solid ${ren.expired ? '#dc2626' : '#0d9488'}` }}
                          >
                            <div className="card-body">
                              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
                                <div>
                                  <strong style={{ color: 'var(--navy)' }}>
                                    {ren.dealLength} ({ren.billingSchedule})
                                  </strong>{' '}
                                  &bull; {ren.startDate} &rarr; {ren.endDate}
                                </div>
                                <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                                  <span className="badge badge-blue">
                                    {ren.licenseCount.toLocaleString()} Licenses
                                  </span>
                                  <span className={`badge ${ren.expired ? 'badge-red' : 'badge-green'}`}>
                                    {ren.expired ? 'Expired' : 'Active'}
                                  </span>
                                  {ren.noticeServed && (
                                    <span className="badge badge-amber">Notice Served</span>
                                  )}
                                  {can('accounts:write') && (
                                    <button
                                      className="btn"
                                      style={{ padding: '3px 8px', fontSize: 12 }}
                                      onClick={() => setEditingRenewal({ ...ren })}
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
                              <div style={{ fontSize: 12, fontWeight: 600, color: 'var(--navy)' }}>
                                Applicable Products:{' '}
                                {covered.length === 0 ? (
                                  <span style={{ color: 'var(--muted)', fontWeight: 400 }}>
                                    None linked
                                  </span>
                                ) : (
                                  covered.map((p) => (
                                    <span key={p.id} className="badge badge-gray" style={{ marginRight: 6 }}>
                                      {p.productName} ({p.orderReference})
                                    </span>
                                  ))
                                )}
                              </div>
                            </div>
                          </div>
                        );
                      })}
                    </div>
                  )}
                </div>
              )}

              {detailTab === 'products' && (
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Product</th>
                      <th>Set</th>
                      <th>Order Reference</th>
                      <th>Linked Renewal &amp; Licenses</th>
                      <th>Agg / Portal Test</th>
                    </tr>
                  </thead>
                  <tbody>
                    {accountProducts.map((p) => {
                      const linkedRenewal = accountRenewals.find(
                        (r) => r.id === p.renewalId || r.applicableProductIds.includes(p.id)
                      );
                      return (
                        <tr key={p.id}>
                          <td style={{ fontWeight: 600 }}>{p.productName}</td>
                          <td>{p.productSet}</td>
                          <td>{p.orderReference}</td>
                          <td>
                            {linkedRenewal ? (
                              <span
                                className={`badge ${
                                  linkedRenewal.expired ? 'badge-red' : 'badge-green'
                                }`}
                              >
                                Ends {linkedRenewal.endDate} ({linkedRenewal.licenseCount.toLocaleString()} lic)
                              </span>
                            ) : (
                              <span className="badge badge-gray">Unlinked</span>
                            )}
                          </td>
                          <td>
                            <span className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}>
                              Agg: {p.passedAggregationTest ? 'Pass' : 'Fail'}
                            </span>{' '}
                            <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-amber'}`}>
                              Portal: {p.passedPortalTest ? 'Pass' : 'Pending'}
                            </span>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              )}

              {detailTab === 'consultancy' && (
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Project Name</th>
                      <th>Type</th>
                      <th>Status</th>
                      <th>Booked</th>
                    </tr>
                  </thead>
                  <tbody>
                    {mockProjects
                      .filter((p) => p.accountId === selected.id)
                      .map((p) => (
                        <tr key={p.id}>
                          <td>{p.projectName}</td>
                          <td>{p.workType}</td>
                          <td>
                            <span className="badge badge-blue">{p.status}</span>
                          </td>
                          <td>{p.bookedDate}</td>
                        </tr>
                      ))}
                  </tbody>
                </table>
              )}

              {detailTab === 'hot' && selected.isHotCustomer && (
                <div className="alert-info" style={{ borderLeftColor: '#dc2626', background: '#fef2f2', color: '#7f1d1d' }}>
                  <strong>HOT Customer Escalation Active:</strong> {selected.hotEscalationLevel ?? 'Priority Watch'}
                  <div style={{ marginTop: 6 }}>
                    Conditionally displayed because <code>isHotCustomer === true</code> (replacing Dataverse JS <code>oh_HideHotTab</code>).
                  </div>
                </div>
              )}

              {detailTab === 'documents' && (
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Document Name</th>
                      <th>Format</th>
                      <th>Status</th>
                      <th>Days</th>
                    </tr>
                  </thead>
                  <tbody>
                    {mockDocuments
                      .filter((d) => d.accountId === selected.id)
                      .map((d) => (
                        <tr key={d.id}>
                          <td>{d.documentName}</td>
                          <td>{d.format}</td>
                          <td>
                            <span className={`badge ${d.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
                              {d.status}
                            </span>
                          </td>
                          <td>{d.totalConsultancyDays}</td>
                        </tr>
                      ))}
                  </tbody>
                </table>
              )}

              {detailTab === 'comments' && (
                <CommentThread
                  entityType="Account"
                  entityId={selected.id}
                  notes={accountNotes}
                  onAddNote={handleAddNote}
                  onDeleteNote={handleDeleteNote}
                  canWrite={can('accounts:write')}
                />
              )}
            </div>
          </div>
        </div>
      )}

      {showCreate && (
        <div className="overlay-center" onClick={() => setShowCreate(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h3>New Customer Account</h3>
              <button className="btn-icon" onClick={() => setShowCreate(false)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleCreate}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label>Account Name *</label>
                    <input
                      className="input"
                      required
                      value={newName}
                      onChange={(e) => setNewName(e.target.value)}
                      placeholder="e.g. Acme Financial Services"
                    />
                  </div>
                  <div className="form-group">
                    <label>Customer Type</label>
                    <select
                      className="select"
                      value={newType}
                      onChange={(e) => setNewType(e.target.value as Account['customerType'])}
                    >
                      <option value="Platform">Platform</option>
                      <option value="Intelligence">Intelligence</option>
                      <option value="Consultancy only">Consultancy only</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label>Platform</label>
                    <input
                      className="input"
                      value={newPlatform}
                      onChange={(e) => setNewPlatform(e.target.value)}
                    />
                  </div>
                  <div className="form-group">
                    <label>Platform Location</label>
                    <input
                      className="input"
                      value={newLocation}
                      onChange={(e) => setNewLocation(e.target.value)}
                    />
                  </div>
                  <div className="form-group">
                    <label>Device Count</label>
                    <input
                      className="input"
                      type="number"
                      value={newDevices}
                      onChange={(e) => setNewDevices(Number(e.target.value))}
                    />
                  </div>
                  <div className="form-group full">
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        checked={newHot}
                        onChange={(e) => setNewHot(e.target.checked)}
                      />
                      Flag as HOT Customer
                    </label>
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setShowCreate(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Save Account
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
