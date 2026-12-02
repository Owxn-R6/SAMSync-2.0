import React, { useEffect, useState } from 'react';
import { Plus, X } from 'lucide-react';
import { fetchWithFallback, postWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockBugs, mockFeatures } from '../data/mockData';
import { BugReport, FeatureRequest } from '../types';

export const BugsFeaturesPage: React.FC = () => {
  const { role, can, currentUserName } = useRole();
  const [tab, setTab] = useState<'bugs' | 'features'>('bugs');
  const [bugs, setBugs] = useState<BugReport[]>(mockBugs);
  const [features, setFeatures] = useState<FeatureRequest[]>(mockFeatures);
  const [showCreate, setShowCreate] = useState(false);

  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [severity, setSeverity] = useState<'Low' | 'Medium' | 'High'>('Medium');
  const [repeatable, setRepeatable] = useState(true);

  useEffect(() => {
    fetchWithFallback<BugReport[]>('/bugs', role, mockBugs).then((r) => setBugs(r.data));
    fetchWithFallback<FeatureRequest[]>('/features', role, mockFeatures).then((r) =>
      setFeatures(r.data)
    );
  }, [role]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!title.trim()) return;
    const today = new Date().toISOString().slice(0, 10);

    if (tab === 'bugs') {
      const payload: BugReport = {
        id: `bug-${Date.now()}`,
        title: title.trim(),
        description: description.trim(),
        repeatable,
        severity,
        createdBy: currentUserName,
        createdOn: today,
      };
      const res = await postWithFallback<BugReport, BugReport>('/bugs', role, payload, () => payload);
      setBugs((prev) => [res.data, ...prev]);
    } else {
      const payload: FeatureRequest = {
        id: `ftr-${Date.now()}`,
        title: title.trim(),
        description: description.trim(),
        priority: severity,
        requestedBy: currentUserName,
        createdOn: today,
      };
      const res = await postWithFallback<FeatureRequest, FeatureRequest>(
        '/features',
        role,
        payload,
        () => payload
      );
      setFeatures((prev) => [res.data, ...prev]);
    }
    setTitle('');
    setDescription('');
    setShowCreate(false);
  };

  const sevBadge = (s: 'Low' | 'Medium' | 'High') =>
    s === 'High' ? 'badge-red' : s === 'Medium' ? 'badge-amber' : 'badge-gray';

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Bugs &amp; Features</h2>
          <p className="page-desc">
            Consolidates <code>oh_bugsandfeatures_1f05d</code> (eliminating duplicate legacy page <code>oh_bugsfeatures_99526</code>).
          </p>
        </div>
        <button
          className="btn btn-primary"
          disabled={!can('bugs:write')}
          onClick={() => setShowCreate(true)}
        >
          <Plus size={15} /> Log {tab === 'bugs' ? 'Bug' : 'Feature'}
        </button>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Logged Bugs</div>
          <div className="kpi-value">{bugs.length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">High Severity Bugs</div>
          <div className="kpi-value">{bugs.filter((b) => b.severity === 'High').length}</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Feature Requests</div>
          <div className="kpi-value">{features.length}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="tabs">
            <button
              className={`tab-btn ${tab === 'bugs' ? 'active' : ''}`}
              onClick={() => setTab('bugs')}
            >
              Bugs ({bugs.length})
            </button>
            <button
              className={`tab-btn ${tab === 'features' ? 'active' : ''}`}
              onClick={() => setTab('features')}
            >
              Feature Requests ({features.length})
            </button>
          </div>

          {tab === 'bugs' ? (
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Title</th>
                    <th>Severity</th>
                    <th>Repeatable</th>
                    <th>Logged By</th>
                    <th>Date</th>
                  </tr>
                </thead>
                <tbody>
                  {bugs.map((b) => (
                    <tr key={b.id}>
                      <td>
                        <div style={{ fontWeight: 600 }}>{b.title}</div>
                        <div style={{ fontSize: 12, color: 'var(--muted)' }}>{b.description}</div>
                      </td>
                      <td>
                        <span className={`badge ${sevBadge(b.severity)}`}>{b.severity}</span>
                      </td>
                      <td>{b.repeatable ? 'Yes' : 'No'}</td>
                      <td>{b.createdBy}</td>
                      <td>{b.createdOn}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Feature Title</th>
                    <th>Priority</th>
                    <th>Requested By</th>
                    <th>Date</th>
                  </tr>
                </thead>
                <tbody>
                  {features.map((f) => (
                    <tr key={f.id}>
                      <td>
                        <div style={{ fontWeight: 600 }}>{f.title}</div>
                        <div style={{ fontSize: 12, color: 'var(--muted)' }}>{f.description}</div>
                      </td>
                      <td>
                        <span className={`badge ${sevBadge(f.priority)}`}>{f.priority}</span>
                      </td>
                      <td>{f.requestedBy}</td>
                      <td>{f.createdOn}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </div>

      {showCreate && (
        <div className="overlay-center" onClick={() => setShowCreate(false)}>
          <div className="modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h3>{tab === 'bugs' ? 'Log Bug Report' : 'Submit Feature Request'}</h3>
              <button className="btn-icon" onClick={() => setShowCreate(false)}>
                <X size={18} />
              </button>
            </div>
            <form onSubmit={handleSubmit}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label>Title *</label>
                    <input
                      className="input"
                      required
                      value={title}
                      onChange={(e) => setTitle(e.target.value)}
                    />
                  </div>
                  <div className="form-group full">
                    <label>Description</label>
                    <textarea
                      className="textarea"
                      rows={3}
                      value={description}
                      onChange={(e) => setDescription(e.target.value)}
                    />
                  </div>
                  <div className="form-group">
                    <label>{tab === 'bugs' ? 'Severity' : 'Priority'}</label>
                    <select
                      className="select"
                      value={severity}
                      onChange={(e) => setSeverity(e.target.value as 'Low' | 'Medium' | 'High')}
                    >
                      <option value="Low">Low</option>
                      <option value="Medium">Medium</option>
                      <option value="High">High</option>
                    </select>
                  </div>
                  {tab === 'bugs' && (
                    <div className="form-group" style={{ justifyContent: 'flex-end' }}>
                      <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                        <input
                          type="checkbox"
                          checked={repeatable}
                          onChange={(e) => setRepeatable(e.target.checked)}
                        />
                        Repeatable
                      </label>
                    </div>
                  )}
                </div>
              </div>
              <div className="modal-footer">
                <button type="button" className="btn" onClick={() => setShowCreate(false)}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Submit
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
};
