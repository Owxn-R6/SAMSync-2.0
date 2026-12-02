import React, { useEffect, useState } from 'react';
import { Building2, Flame, Plus, Search, X } from 'lucide-react';
import { fetchWithFallback, postWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import {
  mockAccountProducts,
  mockAccounts,
  mockDocuments,
  mockProjects,
} from '../data/mockData';
import { Account } from '../types';

export const AccountsPage: React.FC = () => {
  const { role, can } = useRole();
  const [accounts, setAccounts] = useState<Account[]>(mockAccounts);
  const [search, setSearch] = useState('');
  const [platformFilter, setPlatformFilter] = useState('All');
  const [selected, setSelected] = useState<Account | null>(null);
  const [detailTab, setDetailTab] = useState<'summary' | 'products' | 'consultancy' | 'hot' | 'documents'>('summary');
  const [showCreate, setShowCreate] = useState(false);

  const [newName, setNewName] = useState('');
  const [newType, setNewType] = useState<Account['customerType']>('Platform');
  const [newPlatform, setNewPlatform] = useState('Snow License Manager');
  const [newLocation, setNewLocation] = useState('Softcat Hosted (UK South)');
  const [newDevices, setNewDevices] = useState(1000);
  const [newHot, setNewHot] = useState(false);

  useEffect(() => {
    fetchWithFallback<Account[]>('/accounts', role, mockAccounts).then((r) => setAccounts(r.data));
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
    setDetailTab('summary');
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

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Accounts (CRM Core)</h2>
          <p className="page-desc">
            Mirrors Dataverse <code>account</code> + <code>Accounts Overview</code> dashboard. Click any row to inspect tabs and conditional HOT status.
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
          <div className="kpi-label">Total Devices</div>
          <div className="kpi-value">
            {accounts.reduce((sum, a) => sum + a.deviceCount, 0).toLocaleString()}
          </div>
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
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <Building2 size={18} />
                <h3>{selected.name}</h3>
              </div>
              <button className="btn-icon" onClick={() => setSelected(null)}>
                <X size={18} />
              </button>
            </div>

            <div className="drawer-body">
              <div className="tabs">
                <button
                  className={`tab-btn ${detailTab === 'summary' ? 'active' : ''}`}
                  onClick={() => setDetailTab('summary')}
                >
                  Summary
                </button>
                <button
                  className={`tab-btn ${detailTab === 'products' ? 'active' : ''}`}
                  onClick={() => setDetailTab('products')}
                >
                  Products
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
              </div>

              {detailTab === 'summary' && (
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
                    <div className="lbl">Device Count</div>
                    <div className="val">{selected.deviceCount.toLocaleString()}</div>
                  </div>
                  <div className="detail-field">
                    <div className="lbl">Billing / Renewal</div>
                    <div className="val">
                      {selected.billingSchedule} &bull; {selected.renewalDate ?? 'N/A'}
                    </div>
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

              {detailTab === 'products' && (
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Product</th>
                      <th>Set</th>
                      <th>Order Reference</th>
                      <th>Agg / Portal Test</th>
                    </tr>
                  </thead>
                  <tbody>
                    {mockAccountProducts
                      .filter((p) => p.accountId === selected.id)
                      .map((p) => (
                        <tr key={p.id}>
                          <td>{p.productName}</td>
                          <td>{p.productSet}</td>
                          <td>{p.orderReference}</td>
                          <td>
                            <span className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}>
                              Agg: {p.passedAggregationTest ? 'Pass' : 'Fail'}
                            </span>{' '}
                            <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-amber'}`}>
                              Portal: {p.passedPortalTest ? 'Pass' : 'Pending'}
                            </span>
                          </td>
                        </tr>
                      ))}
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
