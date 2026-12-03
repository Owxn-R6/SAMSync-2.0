import React, { useEffect, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ArrowLeft, Pencil, Plus, RotateCcw, Save, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import {
  DocumentAgent,
  DocumentCurrency,
  DocumentProjectTask,
  DocumentRecommendation,
  DocumentSections,
  HealthStatus,
  MasterServer,
  SamDocument,
} from '../types';

type DocTab =
  | 'details'
  | 'signoff'
  | 'overview'
  | 'advice'
  | 'servers'
  | 'smacc'
  | 'atlas'
  | 'currency'
  | 'connectors'
  | 'users'
  | 'agents';

const MODULE_TOGGLES: { key: keyof DocumentSections; label: string; tabId?: DocTab }[] = [
  { key: 'includeSignOff', label: 'Include Sign Off', tabId: 'signoff' },
  { key: 'includeCustomerOverview', label: 'Include Customer Overview', tabId: 'overview' },
  { key: 'includeSnowServers', label: 'Include Snow Servers', tabId: 'servers' },
  { key: 'includeSmaccSettings', label: 'Include SMACC Settings', tabId: 'smacc' },
  { key: 'includeAtlasPlatformSettings', label: 'Include Atlas Platform Settings', tabId: 'atlas' },
  { key: 'includeCurrencyManagement', label: 'Include Currency Management', tabId: 'currency' },
  { key: 'includeSimConnectors', label: 'Include SIM Connectors', tabId: 'connectors' },
  { key: 'includeUsers', label: 'Include Users', tabId: 'users' },
  { key: 'includeSnowAgents', label: 'Include Snow Agents', tabId: 'agents' },
  { key: 'includeAdditionalModules', label: 'Include Additional Modules' },
  { key: 'includeHealthcheckAdvice', label: 'Include Healthcheck Advice', tabId: 'advice' },
  { key: 'includePlatformUtilisation', label: 'Include Platform Utilisation' },
];

export const DocumentDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const { can } = useRole();
  const { showToast } = useToast();
  const {
    documents,
    servers,
    accountProducts,
    contacts,
    updateDocument,
    updateServer,
  } = useSamSyncData();

  const source = documents.find((d) => d.id === id);
  const [draft, setDraft] = useState<SamDocument | undefined>(source);
  const [dirty, setDirty] = useState(false);
  const [savedNotice, setSavedNotice] = useState(false);
  const [tab, setTab] = useState<DocTab>('details');

  const [editingRec, setEditingRec] = useState<DocumentRecommendation | null>(null);
  const [editingCurrency, setEditingCurrency] = useState<DocumentCurrency | null>(null);
  const [editingServer, setEditingServer] = useState<MasterServer | null>(null);
  const [addingAgent, setAddingAgent] = useState<DocumentAgent | null>(null);
  const [newTaskName, setNewTaskName] = useState('');

  useEffect(() => {
    if (source) {
      setDraft({ ...source });
      setDirty(false);
    }
  }, [source]);

  if (!source || !draft) {
    return (
      <div className="card">
        <div className="card-body">
          <h3>Document not found</h3>
          <Link className="btn" to="/documents">
            <ArrowLeft size={14} /> Back to Documents
          </Link>
        </div>
      </div>
    );
  }

  const canWrite = can('documents:write');
  const linkedServers = servers.filter((s) => s.accountId === draft.accountId);
  const linkedProducts = accountProducts.filter((p) => p.accountId === draft.accountId);
  const linkedContacts = contacts.filter((c) => c.accountId === draft.accountId);

  const patch = (fields: Partial<SamDocument>) => {
    setDraft((prev) => {
      if (!prev) return prev;
      const merged = { ...prev, ...fields };
      merged.totalConsultancyDays =
        Number(merged.daysInBusinessHours || 0) + Number(merged.daysOutOfHours || 0);
      return merged;
    });
    setDirty(true);
    setSavedNotice(false);
  };

  const toggleModule = (key: keyof DocumentSections) => {
    if (!canWrite) return;
    patch({
      sections: {
        ...draft.sections,
        [key]: !draft.sections[key],
      },
    });
  };

  const handleSave = () => {
    if (!canWrite) return;
    updateDocument(draft);
    setDirty(false);
    setSavedNotice(true);
    showToast(`Saved document "${draft.documentName}"`);
  };

  const handleDiscard = () => {
    setDraft({ ...source });
    setDirty(false);
    setSavedNotice(false);
    setTab('details');
    showToast('Discarded unsaved document changes', 'info');
  };

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && dirty && canWrite) {
        e.preventDefault();
        handleSave();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  });

  const ragBadge = (s: HealthStatus) =>
    s === 'Green' ? 'badge-green' : s === 'Amber' ? 'badge-amber' : 'badge-red';

  const handleAddProjectTask = (e: React.FormEvent) => {
    e.preventDefault();
    if (!newTaskName.trim() || !canWrite) return;
    const item: DocumentProjectTask = {
      id: `pt-${Date.now()}`,
      taskName: newTaskName.trim(),
      version: 'v1.0',
      taskStatus: 'New',
    };
    patch({ projectTasks: [...draft.projectTasks, item] });
    setNewTaskName('');
  };

  const handleSaveRec = (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingRec) return;
    const exists = draft.recommendations.some((r) => r.id === editingRec.id);
    patch({
      recommendations: exists
        ? draft.recommendations.map((r) => (r.id === editingRec.id ? editingRec : r))
        : [...draft.recommendations, editingRec],
    });
    setEditingRec(null);
  };

  const handleSaveCurrency = (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingCurrency) return;
    const exists = draft.currencies.some((c) => c.id === editingCurrency.id);
    patch({
      currencies: exists
        ? draft.currencies.map((c) => (c.id === editingCurrency.id ? editingCurrency : c))
        : [...draft.currencies, editingCurrency],
    });
    setEditingCurrency(null);
  };

  const handleSaveServer = (e: React.FormEvent) => {
    e.preventDefault();
    if (!editingServer) return;
    updateServer(editingServer);
    setEditingServer(null);
  };

  const handleSaveAgent = (e: React.FormEvent) => {
    e.preventDefault();
    if (!addingAgent || !addingAgent.agentName.trim()) return;
    patch({ agents: [...draft.agents, addingAgent] });
    setAddingAgent(null);
  };

  return (
    <div>
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/documents">
            <ArrowLeft size={15} /> Documents
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <strong style={{ fontSize: 15 }}>{draft.documentName}</strong>
          <span className={`badge ${draft.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
            {draft.status}
          </span>
          {dirty && <span className="badge badge-amber">Unsaved Changes</span>}
          {savedNotice && !dirty && <span className="badge badge-green">Saved</span>}
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn" disabled={!dirty} onClick={handleDiscard}>
            <RotateCcw size={14} /> Discard
          </button>
          <button className="btn btn-primary" disabled={!canWrite || !dirty} onClick={handleSave}>
            <Save size={14} /> Save
          </button>
        </div>
      </div>

      {/* Dynamic Tab Bar Driven by Document Modules */}
      <div className="tabs">
        <button className={`tab-btn ${tab === 'details' ? 'active' : ''}`} onClick={() => setTab('details')}>
          Document Details
        </button>
        {draft.sections.includeSignOff && (
          <button className={`tab-btn ${tab === 'signoff' ? 'active' : ''}`} onClick={() => setTab('signoff')}>
            Sign-Off
          </button>
        )}
        {draft.sections.includeCustomerOverview && (
          <button className={`tab-btn ${tab === 'overview' ? 'active' : ''}`} onClick={() => setTab('overview')}>
            Customer Overview
          </button>
        )}
        {draft.sections.includeHealthcheckAdvice && (
          <button className={`tab-btn ${tab === 'advice' ? 'active' : ''}`} onClick={() => setTab('advice')}>
            Healthcheck Advice
          </button>
        )}
        {draft.sections.includeSnowServers && (
          <button className={`tab-btn ${tab === 'servers' ? 'active' : ''}`} onClick={() => setTab('servers')}>
            Servers
          </button>
        )}
        {draft.sections.includeSmaccSettings && (
          <button className={`tab-btn ${tab === 'smacc' ? 'active' : ''}`} onClick={() => setTab('smacc')}>
            SMACC Settings
          </button>
        )}
        {draft.sections.includeCurrencyManagement && (
          <button className={`tab-btn ${tab === 'currency' ? 'active' : ''}`} onClick={() => setTab('currency')}>
            Currency Management
          </button>
        )}
        {draft.sections.includeAtlasPlatformSettings && (
          <button className={`tab-btn ${tab === 'atlas' ? 'active' : ''}`} onClick={() => setTab('atlas')}>
            Atlas Settings
          </button>
        )}
        {draft.sections.includeSimConnectors && (
          <button className={`tab-btn ${tab === 'connectors' ? 'active' : ''}`} onClick={() => setTab('connectors')}>
            Connectors
          </button>
        )}
        {draft.sections.includeUsers && (
          <button className={`tab-btn ${tab === 'users' ? 'active' : ''}`} onClick={() => setTab('users')}>
            Users
          </button>
        )}
        {draft.sections.includeSnowAgents && (
          <button className={`tab-btn ${tab === 'agents' ? 'active' : ''}`} onClick={() => setTab('agents')}>
            Snow Agents
          </button>
        )}
      </div>

      {/* TAB: Document Details + 12 Module Toggles */}
      {tab === 'details' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Document Details</h3>
            </div>
            <div className="card-body">
              <div className="form-grid">
                <div className="form-group">
                  <label>Document Status</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.status}
                    onChange={(e) => patch({ status: e.target.value as SamDocument['status'] })}
                  >
                    <option value="Draft">Draft</option>
                    <option value="Final">Final</option>
                  </select>
                </div>
                <div className="form-group">
                  <label>Customer</label>
                  <input className="input" disabled value={draft.accountName} />
                </div>
                <div className="form-group">
                  <label>Document Name</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.documentName}
                    onChange={(e) => patch({ documentName: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>Consultant</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.consultant}
                    onChange={(e) => patch({ consultant: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>Document Date</label>
                  <input
                    className="input"
                    type="date"
                    disabled={!canWrite}
                    value={draft.documentDate}
                    onChange={(e) => patch({ documentDate: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>Project</label>
                  <input className="input" disabled value={draft.projectName} />
                </div>
                <div className="form-group">
                  <label>Document Type</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.format}
                    onChange={(e) => patch({ format: e.target.value as SamDocument['format'] })}
                  >
                    <option value="Classic Snow BuildSheet">Classic Snow BuildSheet</option>
                    <option value="Classic Snow Healthcheck">Classic Snow Healthcheck</option>
                    <option value="Atlas Buildsheet">Atlas Buildsheet</option>
                    <option value="Atlas Healthcheck">Atlas Healthcheck</option>
                    <option value="Standard Consultancy">Standard Consultancy</option>
                  </select>
                </div>
                <div className="form-group">
                  <label>Generated Document Filename</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.generatedFileName}
                    onChange={(e) => patch({ generatedFileName: e.target.value })}
                  />
                </div>
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Document Modules (Dynamically Controls Visible Tabs Above)</h3>
            </div>
            <div className="card-body">
              <div className="toggle-grid">
                {MODULE_TOGGLES.map((m) => (
                  <label key={m.key} className="toggle-item">
                    <span style={{ fontWeight: 600, fontSize: 13 }}>{m.label}</span>
                    <input
                      type="checkbox"
                      disabled={!canWrite}
                      checked={draft.sections[m.key]}
                      onChange={() => toggleModule(m.key)}
                    />
                  </label>
                ))}
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Sign-Off + Project Tasks */}
      {tab === 'signoff' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Sign-Off Details</h3>
            </div>
            <div className="card-body">
              <div className="form-grid">
                <div className="form-group">
                  <label>Order Ref</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.orderReference}
                    onChange={(e) => patch({ orderReference: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>PO Number</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.purchaseOrderNumber}
                    onChange={(e) => patch({ purchaseOrderNumber: e.target.value })}
                  />
                </div>
                <div className="form-group full">
                  <label>Name of Scope of Work</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.scopeOfWorkName}
                    onChange={(e) => patch({ scopeOfWorkName: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>Number of Days (In Hours)</label>
                  <input
                    className="input"
                    type="number"
                    step="0.5"
                    disabled={!canWrite}
                    value={draft.daysInBusinessHours}
                    onChange={(e) => patch({ daysInBusinessHours: Number(e.target.value) })}
                  />
                </div>
                <div className="form-group">
                  <label>Number of Days (Out of Hours)</label>
                  <input
                    className="input"
                    type="number"
                    step="0.5"
                    disabled={!canWrite}
                    value={draft.daysOutOfHours}
                    onChange={(e) => patch({ daysOutOfHours: Number(e.target.value) })}
                  />
                </div>
                <div className="form-group">
                  <label>Consultancy Days (Computed)</label>
                  <input className="input" disabled value={draft.totalConsultancyDays} />
                </div>
                <div className="form-group full">
                  <label>Details of Work</label>
                  <textarea
                    className="textarea"
                    rows={3}
                    disabled={!canWrite}
                    value={draft.detailsOfWork}
                    onChange={(e) => patch({ detailsOfWork: e.target.value })}
                  />
                </div>
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Project Tasks ({draft.projectTasks.length})</h3>
            </div>
            <div className="card-body">
              {canWrite && (
                <form onSubmit={handleAddProjectTask} style={{ display: 'flex', gap: 10, marginBottom: 12 }}>
                  <input
                    className="input"
                    style={{ maxWidth: 340 }}
                    placeholder="Add document project task..."
                    value={newTaskName}
                    onChange={(e) => setNewTaskName(e.target.value)}
                  />
                  <button type="submit" className="btn btn-primary">
                    <Plus size={14} /> Add Project Task
                  </button>
                </form>
              )}
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Task</th>
                    <th>Version</th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {draft.projectTasks.map((pt) => (
                    <tr key={pt.id}>
                      <td style={{ fontWeight: 600 }}>{pt.taskName}</td>
                      <td>{pt.version}</td>
                      <td>
                        <select
                          className="select"
                          disabled={!canWrite}
                          value={pt.taskStatus}
                          onChange={(e) =>
                            patch({
                              projectTasks: draft.projectTasks.map((t) =>
                                t.id === pt.id
                                  ? {
                                      ...t,
                                      taskStatus: e.target.value as DocumentProjectTask['taskStatus'],
                                    }
                                  : t
                              ),
                            })
                          }
                        >
                          <option value="New">New</option>
                          <option value="Ongoing">Ongoing</option>
                          <option value="Completed">Completed</option>
                          <option value="Cancelled">Cancelled</option>
                        </select>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Customer Overview */}
      {tab === 'overview' && (
        <div className="card">
          <div className="card-header">
            <h3>Customer Overview Metrics</h3>
          </div>
          <div className="card-body">
            <div className="form-grid">
              <div className="form-group">
                <label>Inventoried Devices</label>
                <input
                  className="input"
                  type="number"
                  disabled={!canWrite}
                  value={draft.overviewInventoriedDevices}
                  onChange={(e) => patch({ overviewInventoriedDevices: Number(e.target.value) })}
                />
              </div>
              <div className="form-group">
                <label>Licensed Devices</label>
                <input
                  className="input"
                  type="number"
                  disabled={!canWrite}
                  value={draft.overviewLicensedDevices}
                  onChange={(e) => patch({ overviewLicensedDevices: Number(e.target.value) })}
                />
              </div>
              <div className="form-group">
                <label>Renewal Date</label>
                <input
                  className="input"
                  type="date"
                  disabled={!canWrite}
                  value={draft.overviewRenewalDate}
                  onChange={(e) => patch({ overviewRenewalDate: e.target.value })}
                />
              </div>
              <div className="form-group">
                <label>Support Cases (Last 12 Months)</label>
                <input
                  className="input"
                  type="number"
                  disabled={!canWrite}
                  value={draft.overviewSupportCases12M}
                  onChange={(e) => patch({ overviewSupportCases12M: Number(e.target.value) })}
                />
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Healthcheck Advice */}
      {tab === 'advice' && (
        <div className="card">
          <div className="card-header">
            <h3>Healthcheck Recommendations ({draft.recommendations.length})</h3>
            {canWrite && (
              <button
                className="btn btn-primary"
                onClick={() =>
                  setEditingRec({
                    id: `rec-${Date.now()}`,
                    severity: 'PRIORITY IMPROVEMENTS REQUIRED',
                    comment: '',
                  })
                }
              >
                <Plus size={14} /> New Recommendation
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Recommendation Comment</th>
                  <th>Severity</th>
                  {canWrite && <th>Action</th>}
                </tr>
              </thead>
              <tbody>
                {draft.recommendations.map((r) => (
                  <tr key={r.id}>
                    <td>{r.comment}</td>
                    <td>
                      <span
                        className={`badge ${
                          r.severity === 'PRIORITY IMPROVEMENTS REQUIRED'
                            ? 'badge-red'
                            : r.severity === 'ENHANCED UTILISATION OPPORTUNITIES'
                            ? 'badge-amber'
                            : 'badge-blue'
                        }`}
                      >
                        {r.severity}
                      </span>
                    </td>
                    {canWrite && (
                      <td>
                        <button
                          className="btn"
                          style={{ padding: '3px 8px', fontSize: 12 }}
                          onClick={() => setEditingRec({ ...r })}
                        >
                          <Pencil size={12} /> Edit
                        </button>
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: Servers */}
      {tab === 'servers' && (
        <div className="card">
          <div className="card-header">
            <h3>Server List ({linkedServers.length})</h3>
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Server Name</th>
                  <th>Purpose</th>
                  <th>App Version</th>
                  <th>OS</th>
                  <th>Spec / Version RAG</th>
                  <th>Backup</th>
                </tr>
              </thead>
              <tbody>
                {linkedServers.map((s) => (
                  <tr
                    key={s.id}
                    className="clickable"
                    onClick={() => setEditingServer({ ...s })}
                  >
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>{s.serverName}</td>
                    <td>{s.purpose}</td>
                    <td>{s.applicationVersion}</td>
                    <td>{s.operatingSystem}</td>
                    <td>
                      <span className={`badge ${ragBadge(s.hardwareSpecStatus)}`}>
                        Spec: {s.hardwareSpecStatus}
                      </span>{' '}
                      <span className={`badge ${ragBadge(s.applicationVersionStatus)}`}>
                        Ver: {s.applicationVersionStatus}
                      </span>
                    </td>
                    <td>{s.backupMethod}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: SMACC Settings (3-column matching video) */}
      {tab === 'smacc' && (
        <div className="card">
          <div className="card-header">
            <h3>SMACC Settings</h3>
          </div>
          <div className="card-body">
            <div className="settings-3col">
              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label>SLM Portal URL</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.smaccSettings.portalUrl}
                    onChange={(e) =>
                      patch({
                        smaccSettings: { ...draft.smaccSettings, portalUrl: e.target.value },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label>Portal Authentication Method</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.smaccSettings.portalAuthMethod}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          portalAuthMethod: e.target.value as 'SSO' | 'User Accounts',
                        },
                      })
                    }
                  >
                    <option value="SSO">SSO</option>
                    <option value="User Accounts">User Accounts</option>
                  </select>
                </div>
                <label className="toggle-item">
                  <span>AD Device Discovery</span>
                  <input
                    type="checkbox"
                    disabled={!canWrite}
                    checked={draft.smaccSettings.adDeviceDiscovery}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          adDeviceDiscovery: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
                <label className="toggle-item">
                  <span>Cloud App Metering</span>
                  <input
                    type="checkbox"
                    disabled={!canWrite}
                    checked={draft.smaccSettings.cloudAppMetering}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          cloudAppMetering: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <label className="toggle-item">
                  <span>Device Quarantine Active</span>
                  <input
                    type="checkbox"
                    disabled={!canWrite}
                    checked={draft.smaccSettings.deviceQuarantineActive}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          deviceQuarantineActive: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
                <div className="form-group">
                  <label>Device Quarantine Days</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.smaccSettings.deviceQuarantineDays}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          deviceQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label>Quarantine Delete Action</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.smaccSettings.quarantineAction}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          quarantineAction: e.target.value as 'Delete' | 'Inactive' | 'Archive',
                        },
                      })
                    }
                  >
                    <option value="Delete">Delete</option>
                    <option value="Inactive">Inactive</option>
                    <option value="Archive">Archive</option>
                  </select>
                </div>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <label className="toggle-item">
                  <span>User Quarantine Active</span>
                  <input
                    type="checkbox"
                    disabled={!canWrite}
                    checked={draft.smaccSettings.userQuarantineActive}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          userQuarantineActive: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
                <div className="form-group">
                  <label>User Quarantine Days</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.smaccSettings.userQuarantineDays}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          userQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label>Compliance Cleanup Months</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.smaccSettings.complianceCleanupMonths}
                    onChange={(e) =>
                      patch({
                        smaccSettings: {
                          ...draft.smaccSettings,
                          complianceCleanupMonths: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Atlas Settings (3-column matching video) */}
      {tab === 'atlas' && (
        <div className="card">
          <div className="card-header">
            <h3>Atlas Platform Settings</h3>
          </div>
          <div className="card-body">
            <div className="settings-3col">
              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label>Portal Authentication Method</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.atlasSettings.portalAuthMethod}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          portalAuthMethod: e.target.value as 'SSO' | 'User Accounts',
                        },
                      })
                    }
                  >
                    <option value="SSO">SSO</option>
                    <option value="User Accounts">User Accounts</option>
                  </select>
                </div>
                <div className="form-group">
                  <label>External Access</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.atlasSettings.externalAccess}
                    onChange={(e) =>
                      patch({
                        atlasSettings: { ...draft.atlasSettings, externalAccess: e.target.value },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label>Allowlist File Extensions</label>
                  <input
                    className="input"
                    disabled={!canWrite}
                    value={draft.atlasSettings.allowlistFileExtensions}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          allowlistFileExtensions: e.target.value,
                        },
                      })
                    }
                  />
                </div>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label>Device Quarantine Days</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.atlasSettings.deviceQuarantineDays}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          deviceQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label>Quarantine Delete Action</label>
                  <select
                    className="select"
                    disabled={!canWrite}
                    value={draft.atlasSettings.deviceQuarantineDeleteAction}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          deviceQuarantineDeleteAction: e.target.value as
                            | 'Delete'
                            | 'Inactive'
                            | 'Archive',
                        },
                      })
                    }
                  >
                    <option value="Delete">Delete</option>
                    <option value="Inactive">Inactive</option>
                    <option value="Archive">Archive</option>
                  </select>
                </div>
                <label className="toggle-item">
                  <span>Enable Atlassian Integration</span>
                  <input
                    type="checkbox"
                    disabled={!canWrite}
                    checked={draft.atlasSettings.enableAtlassianIntegration}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          enableAtlassianIntegration: e.target.checked,
                        },
                      })
                    }
                  />
                </label>
              </div>

              <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
                <div className="form-group">
                  <label>Historic Software Usage Metering (Months)</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.atlasSettings.historicSoftwareUsageMeteringMonths}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          historicSoftwareUsageMeteringMonths: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
                <div className="form-group">
                  <label>User Quarantine Days</label>
                  <input
                    className="input"
                    type="number"
                    disabled={!canWrite}
                    value={draft.atlasSettings.userQuarantineDays}
                    onChange={(e) =>
                      patch({
                        atlasSettings: {
                          ...draft.atlasSettings,
                          userQuarantineDays: Number(e.target.value),
                        },
                      })
                    }
                  />
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Currency Management */}
      {tab === 'currency' && (
        <div className="card">
          <div className="card-header">
            <h3>Currency Management ({draft.currencies.length})</h3>
            {canWrite && (
              <button
                className="btn btn-primary"
                onClick={() =>
                  setEditingCurrency({
                    id: `cur-${Date.now()}`,
                    currencyName: '',
                    description: '',
                    currencyRate: 1,
                    isBaseCurrency: false,
                    healthcheckState: 'Green',
                    comment: '',
                  })
                }
              >
                <Plus size={14} /> New Currency
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Currency</th>
                  <th>Description</th>
                  <th>Rate</th>
                  <th>Base</th>
                  <th>HC State</th>
                  <th>Comment</th>
                </tr>
              </thead>
              <tbody>
                {draft.currencies.map((c) => (
                  <tr
                    key={c.id}
                    className="clickable"
                    onClick={() => canWrite && setEditingCurrency({ ...c })}
                  >
                    <td style={{ fontWeight: 600 }}>{c.currencyName}</td>
                    <td>{c.description}</td>
                    <td>{c.currencyRate}</td>
                    <td>{c.isBaseCurrency ? 'Yes' : 'No'}</td>
                    <td>
                      <span className={`badge ${ragBadge(c.healthcheckState)}`}>
                        {c.healthcheckState}
                      </span>
                    </td>
                    <td>{c.comment}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: Connectors */}
      {tab === 'connectors' && (
        <div className="card">
          <div className="card-header">
            <h3>SIM Connectors &amp; Product Tests ({linkedProducts.length})</h3>
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Product</th>
                  <th>Product Set</th>
                  <th>Schedule</th>
                  <th>Passed Portal Test</th>
                  <th>Passed Aggregation Test</th>
                  <th>Testing Note</th>
                </tr>
              </thead>
              <tbody>
                {linkedProducts.map((p) => (
                  <tr key={p.id}>
                    <td style={{ fontWeight: 600 }}>{p.productName}</td>
                    <td>{p.productSet}</td>
                    <td>{p.schedule}</td>
                    <td>
                      <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-red'}`}>
                        {p.passedPortalTest ? 'Yes' : 'No'}
                      </span>
                    </td>
                    <td>
                      <span
                        className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}
                      >
                        {p.passedAggregationTest ? 'Yes' : 'No'}
                      </span>
                    </td>
                    <td>{p.testingNote}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* TAB: Users & Contact Imports */}
      {tab === 'users' && (
        <div>
          <div className="card">
            <div className="card-header">
              <h3>Contact Imports ({draft.contactImports.length})</h3>
            </div>
            <div className="card-body">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Import Name</th>
                    <th>Import File</th>
                    <th>Status</th>
                    <th>Imported Records</th>
                    <th>Failed Records</th>
                  </tr>
                </thead>
                <tbody>
                  {draft.contactImports.map((ci) => (
                    <tr key={ci.id}>
                      <td style={{ fontWeight: 600 }}>{ci.importName}</td>
                      <td>{ci.importFile}</td>
                      <td>
                        <span className="badge badge-green">{ci.status}</span>
                      </td>
                      <td>{ci.importedRecords}</td>
                      <td>{ci.failedRecords}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Users / Contacts ({linkedContacts.length})</h3>
            </div>
            <div className="card-body">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Full Name</th>
                    <th>Application Username</th>
                    <th>Email</th>
                    <th>Flag on HC (90d+)</th>
                    <th>Application Role</th>
                    <th>Last Activity</th>
                  </tr>
                </thead>
                <tbody>
                  {linkedContacts.map((c) => (
                    <tr key={c.id}>
                      <td style={{ fontWeight: 600 }}>{c.fullName}</td>
                      <td>{c.applicationUsername}</td>
                      <td>{c.email}</td>
                      <td>
                        <span
                          className={`badge ${c.flagOnHealthcheck ? 'badge-amber' : 'badge-green'}`}
                        >
                          {c.flagOnHealthcheck ? 'Yes' : 'No'}
                        </span>
                      </td>
                      <td>{c.applicationRole}</td>
                      <td>{c.lastActivityDate}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* TAB: Snow Agents */}
      {tab === 'agents' && (
        <div className="card">
          <div className="card-header">
            <h3>Snow Agents ({draft.agents.length})</h3>
            {canWrite && (
              <button
                className="btn btn-primary"
                onClick={() =>
                  setAddingAgent({
                    id: `agt-${Date.now()}`,
                    agentName: '',
                    operatingSystem: 'Windows',
                    endpointAddress: '',
                    agentVersion: '7.1.0',
                    loggingLevel: 'Info',
                    cloudAppMetering: true,
                  })
                }
              >
                <Plus size={14} /> New Agent
              </button>
            )}
          </div>
          <div className="card-body">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Agent Name</th>
                  <th>Operating System</th>
                  <th>Endpoint Address</th>
                  <th>Version</th>
                  <th>Cloud App Metering</th>
                </tr>
              </thead>
              <tbody>
                {draft.agents.map((a) => (
                  <tr key={a.id}>
                    <td style={{ fontWeight: 600 }}>{a.agentName}</td>
                    <td>{a.operatingSystem}</td>
                    <td>{a.endpointAddress}</td>
                    <td>{a.agentVersion}</td>
                    <td>{a.cloudAppMetering ? 'Yes' : 'No'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Drawer: Recommendation */}
      {editingRec && (
        <div className="overlay" onClick={() => setEditingRec(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>Healthcheck Recommendation</h3>
              <button className="btn-icon" onClick={() => setEditingRec(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveRec} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-group" style={{ marginBottom: 12 }}>
                  <label>Severity</label>
                  <select
                    className="select"
                    value={editingRec.severity}
                    onChange={(e) =>
                      setEditingRec({
                        ...editingRec,
                        severity: e.target.value as DocumentRecommendation['severity'],
                      })
                    }
                  >
                    <option value="PRIORITY IMPROVEMENTS REQUIRED">PRIORITY IMPROVEMENTS REQUIRED</option>
                    <option value="ENHANCED UTILISATION OPPORTUNITIES">ENHANCED UTILISATION OPPORTUNITIES</option>
                    <option value="BEST PRACTICE ADJUSTMENTS">BEST PRACTICE ADJUSTMENTS</option>
                  </select>
                </div>
                <div className="form-group">
                  <label>Comment *</label>
                  <textarea
                    className="textarea"
                    rows={4}
                    required
                    value={editingRec.comment}
                    onChange={(e) => setEditingRec({ ...editingRec, comment: e.target.value })}
                  />
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingRec(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Save Recommendation
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Drawer: Currency */}
      {editingCurrency && (
        <div className="overlay" onClick={() => setEditingCurrency(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>Currency Management</h3>
              <button className="btn-icon" onClick={() => setEditingCurrency(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveCurrency} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label>Currency Name *</label>
                    <input
                      className="input"
                      required
                      value={editingCurrency.currencyName}
                      onChange={(e) =>
                        setEditingCurrency({ ...editingCurrency, currencyName: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>Rate</label>
                    <input
                      className="input"
                      type="number"
                      step="0.01"
                      value={editingCurrency.currencyRate}
                      onChange={(e) =>
                        setEditingCurrency({
                          ...editingCurrency,
                          currencyRate: Number(e.target.value),
                        })
                      }
                    />
                  </div>
                  <div className="form-group full">
                    <label>Description</label>
                    <input
                      className="input"
                      value={editingCurrency.description}
                      onChange={(e) =>
                        setEditingCurrency({ ...editingCurrency, description: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>HC State</label>
                    <select
                      className="select"
                      value={editingCurrency.healthcheckState}
                      onChange={(e) =>
                        setEditingCurrency({
                          ...editingCurrency,
                          healthcheckState: e.target.value as HealthStatus,
                        })
                      }
                    >
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Red">Red</option>
                    </select>
                  </div>
                  <div className="form-group full">
                    <label>HC Comment</label>
                    <textarea
                      className="textarea"
                      rows={3}
                      value={editingCurrency.comment}
                      onChange={(e) =>
                        setEditingCurrency({ ...editingCurrency, comment: e.target.value })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingCurrency(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Save Currency
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Drawer: Edit Server RAG / Spec */}
      {editingServer && (
        <div className="overlay" onClick={() => setEditingServer(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>{editingServer.serverName}</h3>
              <button className="btn-icon" onClick={() => setEditingServer(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveServer} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group">
                    <label>Application Version</label>
                    <input
                      className="input"
                      disabled={!canWrite}
                      value={editingServer.applicationVersion}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, applicationVersion: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group">
                    <label>Spec RAG</label>
                    <select
                      className="select"
                      disabled={!canWrite}
                      value={editingServer.hardwareSpecStatus}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          hardwareSpecStatus: e.target.value as HealthStatus,
                        })
                      }
                    >
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Red">Red</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label>Version RAG</label>
                    <select
                      className="select"
                      disabled={!canWrite}
                      value={editingServer.applicationVersionStatus}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          applicationVersionStatus: e.target.value as HealthStatus,
                        })
                      }
                    >
                      <option value="Green">Green</option>
                      <option value="Amber">Amber</option>
                      <option value="Red">Red</option>
                    </select>
                  </div>
                  <div className="form-group full">
                    <label>Spec Comment</label>
                    <input
                      className="input"
                      disabled={!canWrite}
                      value={editingServer.hardwareSpecComment}
                      onChange={(e) =>
                        setEditingServer({ ...editingServer, hardwareSpecComment: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group full">
                    <label>Version Comment</label>
                    <input
                      className="input"
                      disabled={!canWrite}
                      value={editingServer.applicationVersionComment}
                      onChange={(e) =>
                        setEditingServer({
                          ...editingServer,
                          applicationVersionComment: e.target.value,
                        })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setEditingServer(null)}>
                  Cancel
                </button>
                {canWrite && (
                  <button type="submit" className="btn btn-primary">
                    Save Server
                  </button>
                )}
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Drawer: Add Agent */}
      {addingAgent && (
        <div className="overlay" onClick={() => setAddingAgent(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <h3>New Snow Agent</h3>
              <button className="btn-icon" onClick={() => setAddingAgent(null)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSaveAgent} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
              <div className="drawer-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label>Agent Name *</label>
                    <input
                      className="input"
                      required
                      value={addingAgent.agentName}
                      onChange={(e) => setAddingAgent({ ...addingAgent, agentName: e.target.value })}
                    />
                  </div>
                  <div className="form-group">
                    <label>Operating System</label>
                    <select
                      className="select"
                      value={addingAgent.operatingSystem}
                      onChange={(e) =>
                        setAddingAgent({
                          ...addingAgent,
                          operatingSystem: e.target.value as DocumentAgent['operatingSystem'],
                        })
                      }
                    >
                      <option value="Windows">Windows</option>
                      <option value="Mac">Mac</option>
                      <option value="Linux">Linux</option>
                      <option value="Unix">Unix</option>
                      <option value="Other">Other</option>
                    </select>
                  </div>
                  <div className="form-group">
                    <label>Agent Version</label>
                    <input
                      className="input"
                      value={addingAgent.agentVersion}
                      onChange={(e) =>
                        setAddingAgent({ ...addingAgent, agentVersion: e.target.value })
                      }
                    />
                  </div>
                  <div className="form-group full">
                    <label>Endpoint Address</label>
                    <input
                      className="input"
                      value={addingAgent.endpointAddress}
                      onChange={(e) =>
                        setAddingAgent({ ...addingAgent, endpointAddress: e.target.value })
                      }
                    />
                  </div>
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setAddingAgent(null)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Add Agent
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
