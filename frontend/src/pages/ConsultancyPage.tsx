import React, { useEffect, useState } from 'react';
import { Briefcase, Pencil, Plus, Save, X } from 'lucide-react';
import { fetchWithFallback, postWithFallback, putWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { CommentThread } from '../components/CommentThread';
import { mockAccounts, mockNotes, mockProjects } from '../data/mockData';
import { ConsultancyProject, TimelineNote } from '../types';

export const ConsultancyPage: React.FC = () => {
  const { role, can } = useRole();
  const [projects, setProjects] = useState<ConsultancyProject[]>(mockProjects);
  const [notes, setNotes] = useState<TimelineNote[]>(mockNotes);
  const [selected, setSelected] = useState<ConsultancyProject | null>(null);
  const [detailTab, setDetailTab] = useState<'overview' | 'comments'>('overview');
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState<ConsultancyProject | null>(null);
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
    fetchWithFallback<TimelineNote[]>('/notes?entityType=Project', role, mockNotes).then((r) => {
      if (r.fromApi) setNotes(r.data);
    });
  }, [role]);

  const showFinance = can('consultancy:finance');

  const handleOpenProject = (proj: ConsultancyProject) => {
    setSelected(proj);
    setDraft({ ...proj });
    setEditing(false);
    setDetailTab('overview');
  };

  const handleSaveEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!draft) return;

    const matchedAcc = mockAccounts.find((a) => a.id === draft.accountId);
    const updatedPayload: ConsultancyProject = {
      ...draft,
      accountName: matchedAcc?.name ?? draft.accountName,
    };

    const res = await putWithFallback<ConsultancyProject, ConsultancyProject>(
      `/consultancy/${updatedPayload.id}`,
      role,
      updatedPayload,
      () => updatedPayload
    );

    setProjects((prev) => prev.map((p) => (p.id === res.data.id ? res.data : p)));
    setSelected(res.data);
    setDraft({ ...res.data });
    setEditing(false);
  };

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

  const projectNotes = selected
    ? notes.filter((n) => n.entityType === 'Project' && n.entityId === selected.id)
    : [];

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Consultancy Projects</h2>
          <p className="page-desc">
            Editable consultancy projects replacing <code>oh_ConsultanctProjects</code>, with conditional Order Details and timeline comments/attachments.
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
                  <tr key={p.id} className="clickable" onClick={() => handleOpenProject(p)}>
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
          <div className="drawer" style={{ width: 'min(780px, 95vw)' }} onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <Briefcase size={18} />
                <h3>{selected.projectName}</h3>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                {can('consultancy:write') && detailTab === 'overview' && !editing && (
                  <button
                    className="btn"
                    style={{ padding: '4px 10px', fontSize: 12 }}
                    onClick={() => {
                      setDraft({ ...selected });
                      setEditing(true);
                    }}
                  >
                    <Pencil size={13} /> Edit Project
                  </button>
                )}
                <button className="btn-icon" onClick={() => setSelected(null)}>
                  <X size={18} />
                </button>
              </div>
            </div>

            <div className="drawer-body">
              <div className="tabs">
                <button
                  className={`tab-btn ${detailTab === 'overview' ? 'active' : ''}`}
                  onClick={() => setDetailTab('overview')}
                >
                  Overview &amp; Order Details
                </button>
                <button
                  className={`tab-btn ${detailTab === 'comments' ? 'active' : ''}`}
                  onClick={() => setDetailTab('comments')}
                >
                  Comments &amp; Files ({projectNotes.length})
                </button>
              </div>

              {detailTab === 'overview' && !editing && (
                <>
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
                </>
              )}

              {detailTab === 'overview' && editing && draft && (
                <form onSubmit={handleSaveEdit}>
                  <div className="form-grid">
                    <div className="form-group full">
                      <label>Project Name *</label>
                      <input
                        className="input"
                        required
                        value={draft.projectName}
                        onChange={(e) => setDraft({ ...draft, projectName: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label>Customer</label>
                      <select
                        className="select"
                        value={draft.accountId}
                        onChange={(e) => setDraft({ ...draft, accountId: e.target.value })}
                      >
                        {mockAccounts.map((a) => (
                          <option key={a.id} value={a.id}>
                            {a.name}
                          </option>
                        ))}
                      </select>
                    </div>
                    <div className="form-group">
                      <label>Consultant</label>
                      <input
                        className="input"
                        value={draft.consultant}
                        onChange={(e) => setDraft({ ...draft, consultant: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label>Status</label>
                      <select
                        className="select"
                        value={draft.status}
                        onChange={(e) =>
                          setDraft({
                            ...draft,
                            status: e.target.value as ConsultancyProject['status'],
                          })
                        }
                      >
                        <option value="New">New</option>
                        <option value="In Progress">In Progress</option>
                        <option value="Awaiting Sign-Off">Awaiting Sign-Off</option>
                        <option value="Completed">Completed</option>
                      </select>
                    </div>
                    <div className="form-group">
                      <label>Work Type</label>
                      <select
                        className="select"
                        value={draft.workType}
                        onChange={(e) =>
                          setDraft({
                            ...draft,
                            workType: e.target.value as ConsultancyProject['workType'],
                          })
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
                        value={draft.estimatedHours}
                        onChange={(e) =>
                          setDraft({ ...draft, estimatedHours: Number(e.target.value) })
                        }
                      />
                    </div>
                    <div className="form-group">
                      <label>Booked Date</label>
                      <input
                        className="input"
                        type="date"
                        value={draft.bookedDate}
                        onChange={(e) => setDraft({ ...draft, bookedDate: e.target.value })}
                      />
                    </div>
                    <div className="form-group full">
                      <label>Description</label>
                      <textarea
                        className="textarea"
                        rows={2}
                        value={draft.description}
                        onChange={(e) => setDraft({ ...draft, description: e.target.value })}
                      />
                    </div>
                    <div className="form-group">
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <input
                          type="checkbox"
                          checked={draft.chargeable}
                          onChange={(e) => setDraft({ ...draft, chargeable: e.target.checked })}
                        />
                        Chargeable Project
                      </label>
                    </div>
                    <div className="form-group">
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <input
                          type="checkbox"
                          checked={draft.invoiced}
                          onChange={(e) => setDraft({ ...draft, invoiced: e.target.checked })}
                        />
                        Invoiced
                      </label>
                    </div>

                    {draft.chargeable && (
                      <>
                        <div className="form-group">
                          <label>Order Reference</label>
                          <input
                            className="input"
                            value={draft.orderReference}
                            onChange={(e) => setDraft({ ...draft, orderReference: e.target.value })}
                          />
                        </div>
                        <div className="form-group">
                          <label>Purchase Order Reference</label>
                          <input
                            className="input"
                            value={draft.purchaseOrderReference}
                            onChange={(e) =>
                              setDraft({ ...draft, purchaseOrderReference: e.target.value })
                            }
                          />
                        </div>
                        <div className="form-group full">
                          <label>Statement of Work Name</label>
                          <input
                            className="input"
                            value={draft.statementOfWorkName}
                            onChange={(e) =>
                              setDraft({ ...draft, statementOfWorkName: e.target.value })
                            }
                          />
                        </div>
                        {showFinance && (
                          <>
                            <div className="form-group">
                              <label>Revenue (£)</label>
                              <input
                                className="input"
                                type="number"
                                value={draft.revenue}
                                onChange={(e) =>
                                  setDraft({ ...draft, revenue: Number(e.target.value) })
                                }
                              />
                            </div>
                            <div className="form-group">
                              <label>Gross Profit (£)</label>
                              <input
                                className="input"
                                type="number"
                                value={draft.grossProfit}
                                onChange={(e) =>
                                  setDraft({ ...draft, grossProfit: Number(e.target.value) })
                                }
                              />
                            </div>
                          </>
                        )}
                      </>
                    )}
                  </div>

                  <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 10, marginTop: 16 }}>
                    <button type="button" className="btn" onClick={() => setEditing(false)}>
                      Cancel
                    </button>
                    <button type="submit" className="btn btn-primary">
                      <Save size={14} /> Save Project Changes
                    </button>
                  </div>
                </form>
              )}

              {detailTab === 'comments' && (
                <CommentThread
                  entityType="Project"
                  entityId={selected.id}
                  notes={projectNotes}
                  onAddNote={handleAddNote}
                  onDeleteNote={handleDeleteNote}
                  canWrite={can('consultancy:write')}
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
