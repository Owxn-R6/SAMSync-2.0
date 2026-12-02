import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Plus, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { ConsultancyProject } from '../types';

export const ConsultancyPage: React.FC = () => {
  const { can } = useRole();
  const { projects, accounts, addProject } = useSamSyncData();
  const navigate = useNavigate();

  const [showCreate, setShowCreate] = useState(false);
  const [name, setName] = useState('');
  const [accountId, setAccountId] = useState(accounts[0]?.id ?? 'acc-001');
  const [workType, setWorkType] = useState<ConsultancyProject['workType']>('Healthcheck');
  const [hours, setHours] = useState(16);
  const [chargeable, setChargeable] = useState(true);

  const showFinance = can('consultancy:finance');

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) return;
    const acc = accounts.find((a) => a.id === accountId) ?? accounts[0];
    const id = `prj-${Date.now()}`;
    const payload: ConsultancyProject = {
      id,
      projectName: name.trim(),
      accountId: acc.id,
      accountName: acc.name,
      consultant: 'Alex Mercer',
      ownerName: 'Owen Harrison',
      status: 'New',
      workType,
      estimatedHours: Number(hours) || 8,
      chargeable,
      invoiced: false,
      revenue: chargeable ? Number(hours) * 200 : 0,
      grossProfit: chargeable ? Number(hours) * 130 : 0,
      orderReference: chargeable ? 'ORD-NEW-01' : '',
      purchaseOrderReference: '',
      statementOfWorkName: '',
      bookedDate: new Date().toISOString().slice(0, 10),
      description: 'Created in SAMSync 2.0.',
    };
    await addProject(payload);
    setName('');
    setShowCreate(false);
    navigate(`/consultancy/${id}`);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Active Consultancy Projects</h2>
          <p className="page-desc">
            Click any project to open its full-page workspace (General, Timeline/Attachments, Consultant &amp; Order Details, Tasks, Documents).
          </p>
        </div>
        <button
          className="btn btn-primary"
          disabled={!can('consultancy:write')}
          onClick={() => setShowCreate(true)}
        >
          <Plus size={15} /> New Consultancy Project
        </button>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Total Projects</div>
          <div className="kpi-value">{projects.length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Chargeable</div>
          <div className="kpi-value">{projects.filter((p) => p.chargeable).length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Pending Invoice</div>
          <div className="kpi-value">
            {projects.filter((p) => p.chargeable && !p.invoiced).length}
          </div>
        </div>
        {showFinance && (
          <div className="kpi-card">
            <div className="kpi-label">Pipeline Revenue</div>
            <div className="kpi-value">
              £{projects.reduce((s, p) => s + p.revenue, 0).toLocaleString()}
            </div>
          </div>
        )}
      </div>

      <div className="card">
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Customer</th>
                  <th>Project Name</th>
                  <th>Owner</th>
                  <th>Consultant</th>
                  <th>Consultancy Type</th>
                  <th>Status</th>
                  <th>Project Booked</th>
                  <th>Chargeable</th>
                  <th>Invoiced</th>
                  <th>OREF</th>
                  {showFinance && <th>Revenue</th>}
                </tr>
              </thead>
              <tbody>
                {projects.map((p) => (
                  <tr
                    key={p.id}
                    className="clickable"
                    onClick={() => navigate(`/consultancy/${p.id}`)}
                  >
                    <td>{p.accountName}</td>
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>{p.projectName}</td>
                    <td>{p.ownerName}</td>
                    <td>{p.consultant}</td>
                    <td>{p.workType}</td>
                    <td>
                      <span className="badge badge-blue">{p.status}</span>
                    </td>
                    <td>{p.bookedDate}</td>
                    <td>{p.chargeable ? 'Yes' : 'No'}</td>
                    <td>
                      <span className={`badge ${p.invoiced ? 'badge-green' : 'badge-amber'}`}>
                        {p.invoiced ? 'Yes' : 'No'}
                      </span>
                    </td>
                    <td>{p.orderReference || '—'}</td>
                    {showFinance && <td>£{p.revenue.toLocaleString()}</td>}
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
              <h3>New Consultancy Project</h3>
              <button className="btn-icon" onClick={() => setShowCreate(false)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleCreate}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label>Project Name *</label>
                    <input
                      className="input"
                      required
                      value={name}
                      onChange={(e) => setName(e.target.value)}
                      placeholder="e.g. Q1 SLM Healthcheck"
                    />
                  </div>
                  <div className="form-group">
                    <label>Customer</label>
                    <select
                      className="select"
                      value={accountId}
                      onChange={(e) => setAccountId(e.target.value)}
                    >
                      {accounts.map((a) => (
                        <option key={a.id} value={a.id}>
                          {a.name}
                        </option>
                      ))}
                    </select>
                  </div>
                  <div className="form-group">
                    <label>Work Type</label>
                    <select
                      className="select"
                      value={workType}
                      onChange={(e) =>
                        setWorkType(e.target.value as ConsultancyProject['workType'])
                      }
                    >
                      <option value="Healthcheck">Healthcheck</option>
                      <option value="Implementation">Implementation</option>
                      <option value="Migration">Migration</option>
                      <option value="Scoping">Scoping</option>
                      <option value="Upgrade">Upgrade</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label>Estimated Hours</label>
                    <input
                      className="input"
                      type="number"
                      value={hours}
                      onChange={(e) => setHours(Number(e.target.value))}
                    />
                  </div>
                  <div className="form-group" style={{ justifyContent: 'flex-end' }}>
                    <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <input
                        type="checkbox"
                        checked={chargeable}
                        onChange={(e) => setChargeable(e.target.checked)}
                      />
                      Chargeable Project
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
