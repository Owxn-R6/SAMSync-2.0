import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Flame, Plus, Search, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { Account } from '../types';

export const AccountsPage: React.FC = () => {
  const { can } = useRole();
  const { accounts, renewals, addAccount } = useSamSyncData();
  const navigate = useNavigate();

  const [search, setSearch] = useState('');
  const [platformFilter, setPlatformFilter] = useState('All');
  const [showCreate, setShowCreate] = useState(false);

  const [newName, setNewName] = useState('');
  const [newType, setNewType] = useState<Account['customerType']>('Platform');
  const [newPlatform, setNewPlatform] = useState('Snow License Manager');
  const [newLocation, setNewLocation] = useState('Softcat Hosted (UK South)');
  const [newDevices, setNewDevices] = useState(1000);
  const [newHot, setNewHot] = useState(false);

  const platforms = ['All', ...Array.from(new Set(accounts.map((a) => a.platform)))];

  const filtered = accounts.filter((a) => {
    const matchesSearch =
      a.name.toLowerCase().includes(search.toLowerCase()) ||
      (a.serviceNowId ?? '').toLowerCase().includes(search.toLowerCase());
    const matchesPlatform = platformFilter === 'All' || a.platform === platformFilter;
    return matchesSearch && matchesPlatform;
  });

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newName.trim()) return;

    const id = `acc-${Date.now()}`;
    const payload: Account = {
      id,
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
      l3Escalation: 'Owen Harrison',
      itxmSpecialist: 'Daniel Cho',
      accountManager: 'Claire Bennett',
      billingSchedule: 'Annual',
      vendors: 'Microsoft',
      includeAmsInReports: false,
      enableTier2Uploads: false,
      archiveMachines: false,
      saasReporting: false,
    };

    await addAccount(payload);
    setNewName('');
    setNewHot(false);
    setShowCreate(false);
    navigate(`/accounts/${id}`);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>My Active Accounts</h2>
          <p className="page-desc">
            Click any customer row to open the full-page Account workspace (Summary, Timeline, Renewals, Products, Intelligence, Documents).
          </p>
        </div>
        <button
          className="btn btn-primary"
          disabled={!can('accounts:write')}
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
                  <th>Platform</th>
                  <th>Platform Location</th>
                  <th>Renewal Date</th>
                  <th>ITXM Specialist</th>
                  <th>Is Managed Service</th>
                  <th>Analyst Aligned</th>
                  <th>HOT</th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((acc) => (
                  <tr
                    key={acc.id}
                    className="clickable"
                    onClick={() => navigate(`/accounts/${acc.id}`)}
                  >
                    <td>
                      <div style={{ fontWeight: 600, color: 'var(--accent)' }}>{acc.name}</div>
                      <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                        {acc.serviceNowId ?? 'Unmapped SN ID'}
                      </div>
                    </td>
                    <td>{acc.platform}</td>
                    <td>{acc.platformLocation}</td>
                    <td>{acc.renewalDate ?? '—'}</td>
                    <td>{acc.itxmSpecialist}</td>
                    <td>
                      <span className={`badge ${acc.isManagedService ? 'badge-green' : 'badge-gray'}`}>
                        {acc.isManagedService ? 'Yes' : 'No'}
                      </span>
                    </td>
                    <td>{acc.intelligenceAnalyst}</td>
                    <td>
                      {acc.isHotCustomer ? (
                        <span className="badge badge-red">
                          <Flame size={12} /> Yes
                        </span>
                      ) : (
                        <span className="badge badge-gray">No</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>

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
                  Create &amp; Open
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
