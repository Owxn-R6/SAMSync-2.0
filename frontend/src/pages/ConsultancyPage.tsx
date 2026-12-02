import React, { useEffect, useState } from 'react';
import { Briefcase, Plus, X } from 'lucide-react';
import { fetchWithFallback, postWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockAccounts, mockProjects } from '../data/mockData';
import { ConsultancyProject } from '../types';

export const ConsultancyPage: React.FC = () => {
  const { role, can } = useRole();
  const [projects, setProjects] = useState<ConsultancyProject[]>(mockProjects);
  const [selected, setSelected] = useState<ConsultancyProject | null>(null);
  const [showCreate, setShowCreate] = useState(false);

  const [name, setName] = useState('');
  const [accountId, setAccountId] = useState(mockAccounts[0].id);
  const [workType, setWorkType] = useState<ConsultancyProject['workType']>('Healthcheck');
  const [hours, setHours] = useState(16);
  const [chargeable, setChargeable] = useState(true);

  useEffect(() => {
    fetchWithFallback<ConsultancyProject[]>('/consultancy', role, mockProjects).then((r) =>
      setProjects(r.data)
    );
  }, [role]);

  const showFinance = can('consultancy:finance');

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim()) return;
    const acc = mockAccounts.find((a) => a.id === accountId) ?? mockAccounts[0];
    const payload: ConsultancyProject = {
      id: `prj-${Date.now()}`,
      projectName: name.trim(),
      accountId: acc.id,
      accountName: acc.name,
      consultant: 'Alex Mercer',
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
      description: 'Created in SAMSync 2.0 web frame.',
    };
    const res = await postWithFallback<ConsultancyProject, ConsultancyProject>(
      '/consultancy',
      role,
      payload,
      () => payload
    );
    setProjects((prev) => [res.data, ...prev]);
    setName('');
    setShowCreate(false);
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Consultancy Projects</h2>
          <p className="page-desc">
            Replaces misspelled Dataverse table <code>oh_ConsultanctProjects</code> and <code>Project Overview</code> dashboard.
          </p>
        </div>
        <button
          className="btn btn-primary"
          disabled={!can('consultancy:write')}
          onClick={() => setShowCreate(true)}
        >
          <Plus size={15} /> New Project
        </button>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Total Projects</div>
          <div className="kpi-value">{projects.length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Chargeable Projects</div>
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
            <div className="kpi-label">Total Pipeline Revenue</div>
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
                  <th>Project Name</th>
                  <th>Customer</th>
                  <th>Consultant</th>
                  <th>Work Type</th>
                  <th>Status</th>
                  <th>Est. Hours</th>
                  <th>Chargeable</th>
                  <th>Invoiced</th>
                  {showFinance && <th>Revenue</th>}
                </tr>
              </thead>
              <tbody>
                {projects.map((p) => (
                  <tr key={p.id} className="clickable" onClick={() => setSelected(p)}>
                    <td style={{ fontWeight: 600, color: 'var(--navy)' }}>{p.projectName}</td>
                    <td>{p.accountName}</td>
                    <td>{p.consultant}</td>
                    <td>{p.workType}</td>
                    <td>
                      <span className="badge badge-blue">{p.status}</span>
                    </td>
                    <td>{p.estimatedHours}h</td>
                    <td>
                      <span className={`badge ${p.chargeable ? 'badge-green' : 'badge-gray'}`}>
                        {p.chargeable ? 'Yes' : 'Non-Chargeable'}
                      </span>
                    </td>
                    <td>
                      <span className={`badge ${p.invoiced ? 'badge-green' : 'badge-amber'}`}>
                        {p.invoiced ? 'Invoiced' : 'Pending'}
                      </span>
                    </td>
                    {showFinance && <td>£{p.revenue.toLocaleString()}</td>}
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
                <Briefcase size={18} />
                <h3>{selected.projectName}</h3>
              </div>
              <button className="btn-icon" onClick={() => setSelected(null)}>
                <X size={18} />
              </button>
            </div>
            <div className="drawer-body">
              <div className="detail-grid" style={{ marginBottom: 16 }}>
                <div className="detail-field">
                  <div className="lbl">Customer</div>
                  <div className="val">{selected.accountName}</div>
                </div>
                <div className="detail-field">
                  <div className="lbl">Consultant</div>
                  <div className="val">{selected.consultant}</div>
                </div>
                <div className="detail-field">
                  <div className="lbl">Work Type &amp; Status</div>
                  <div className="val">
                    {selected.workType} &bull; {selected.status}
                  </div>
                </div>
                <div className="detail-field">
                  <div className="lbl">Booked Date / Est. Hours</div>
                  <div className="val">
                    {selected.bookedDate} ({selected.estimatedHours}h)
                  </div>
                </div>
                <div className="detail-field" style={{ gridColumn: '1 / -1' }}>
                  <div className="lbl">Description</div>
                  <div className="val">{selected.description}</div>
                </div>
              </div>

              {selected.chargeable ? (
                <div className="card">
                  <div className="card-header">
                    <h3>Order &amp; Invoicing Details (Conditional: Chargeable = Yes)</h3>
                  </div>
                  <div className="card-body">
                    <div className="detail-grid">
                      <div className="detail-field">
                        <div className="lbl">Order Reference</div>
                        <div className="val">{selected.orderReference || '—'}</div>
                      </div>
                      <div className="detail-field">
                        <div className="lbl">Purchase Order Reference</div>
                        <div className="val">{selected.purchaseOrderReference || '—'}</div>
                      </div>
                      <div className="detail-field">
                        <div className="lbl">Statement of Work</div>
                        <div className="val">{selected.statementOfWorkName || '—'}</div>
                      </div>
                      <div className="detail-field">
                        <div className="lbl">Invoiced Status</div>
                        <div className="val">{selected.invoiced ? 'Invoiced' : 'Awaiting CJT'}</div>
                      </div>
                      {showFinance && (
                        <>
                          <div className="detail-field">
                            <div className="lbl">Revenue</div>
                            <div className="val">£{selected.revenue.toLocaleString()}</div>
                          </div>
                          <div className="detail-field">
                            <div className="lbl">Gross Profit</div>
                            <div className="val">£{selected.grossProfit.toLocaleString()}</div>
                          </div>
                        </>
                      )}
                    </div>
                  </div>
                </div>
              ) : (
                <div className="alert-info">
                  Order Details section hidden because <code>chargeable === false</code> (replaces Dataverse JS <code>oh_HideOrderDetails</code>).
                </div>
              )}
            </div>
          </div>
        </div>
      )}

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
                      {mockAccounts.map((a) => (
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
                  Create Project
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
