import React, { useState } from 'react';
import { Plus, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { BugReport, FeatureRequest } from '../types';

export const BugsFeaturesPage: React.FC = () => {
  const { can, currentUserName } = useRole();
  const { bugs, features, addBug, addFeature } = useSamSyncData();
  const [tab, setTab] = useState<'bugs' | 'features'>('bugs');
  const [showCreate, setShowCreate] = useState(false);

  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [severity, setSeverity] = useState<'Low' | 'Medium' | 'High'>('Medium');
  const [repeatable, setRepeatable] = useState(true);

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
      await addBug(payload);
    } else {
      const payload: FeatureRequest = {
        id: `ftr-${Date.now()}`,
        title: title.trim(),
        description: description.trim(),
        priority: severity,
        requestedBy: currentUserName,
        createdOn: today,
      };
      await addFeature(payload);
    }
    setTitle('');
    setDescription('');
    setShowCreate(false);
  };

  const sevBadge = (s: 'Low' | 'Medium' | 'High') =>
    s === 'High' ? 'badge-red' : s === 'Medium' ? 'badge-amber' : 'badge-gray';

  // Pie Chart Math
  const totalItems = Math.max(1, bugs.length + features.length);
  const bugRatio = bugs.length / totalItems;
  const radius = 52;
  const circumference = 2 * Math.PI * radius;
  const bugArc = bugRatio * circumference;

  const bugPriorityCounts = {
    High: bugs.filter((b) => b.severity === 'High').length,
    Medium: bugs.filter((b) => b.severity === 'Medium').length,
    Low: bugs.filter((b) => b.severity === 'Low').length,
  };
  const featurePriorityCounts = {
    High: features.filter((f) => f.priority === 'High').length,
    Medium: features.filter((f) => f.priority === 'Medium').length,
    Low: features.filter((f) => f.priority === 'Low').length,
  };

  const maxBar = Math.max(
    1,
    bugPriorityCounts.High,
    bugPriorityCounts.Medium,
    bugPriorityCounts.Low,
    featurePriorityCounts.High,
    featurePriorityCounts.Medium,
    featurePriorityCounts.Low
  );

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Bugs and Feature Requests</h2>
          <p className="page-desc">
            Mirrors Canvas App <code>oh_bugsandfeatures_1f05d</code> with live Pie &amp; Priority Bar breakdowns.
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

      {/* 3 Visual Charts matching SAMSync_1.0.mp4 */}
      <div className="charts-3col">
        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <h3>Bugs and Features Breakdown</h3>
          </div>
          <div className="card-body" style={{ display: 'flex', alignItems: 'center', gap: 18 }}>
            <svg width="130" height="130" viewBox="0 0 130 130">
              <circle
                cx="65"
                cy="65"
                r={radius}
                fill="none"
                stroke="#7A3FF1"
                strokeWidth="22"
              />
              <circle
                cx="65"
                cy="65"
                r={radius}
                fill="none"
                stroke="#F06BC8"
                strokeWidth="22"
                strokeDasharray={`${bugArc} ${circumference}`}
                transform="rotate(-90 65 65)"
              />
              <text
                x="65"
                y="69"
                textAnchor="middle"
                fontSize="14"
                fontWeight="700"
                fill="var(--text)"
              >
                {bugs.length + features.length}
              </text>
            </svg>
            <div style={{ display: 'flex', flexDirection: 'column', gap: 8, fontSize: 13 }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <span style={{ width: 12, height: 12, borderRadius: 3, background: '#F06BC8' }} />
                <strong>Bugs:</strong> {bugs.length}
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <span style={{ width: 12, height: 12, borderRadius: 3, background: '#7A3FF1' }} />
                <strong>Features:</strong> {features.length}
              </div>
            </div>
          </div>
        </div>

        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <h3>Feature Breakdown on Priority</h3>
          </div>
          <div className="card-body">
            <svg width="100%" height="130" viewBox="0 0 240 130">
              {(['High', 'Medium', 'Low'] as const).map((level, idx) => {
                const count = featurePriorityCounts[level];
                const barH = Math.round((count / maxBar) * 82);
                const x = 35 + idx * 70;
                const y = 100 - barH;
                const color = level === 'High' ? '#ef4444' : level === 'Medium' ? '#f59e0b' : '#A06BFF';
                return (
                  <g key={level}>
                    <rect x={x} y={y} width="34" height={Math.max(4, barH)} rx="4" fill={color} />
                    <text x={x + 17} y={y - 5} textAnchor="middle" fontSize="11" fontWeight="700" fill="var(--text)">
                      {count}
                    </text>
                    <text x={x + 17} y="118" textAnchor="middle" fontSize="11" fill="var(--muted)">
                      {level}
                    </text>
                  </g>
                );
              })}
            </svg>
          </div>
        </div>

        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <h3>Bug Breakdown on Priority</h3>
          </div>
          <div className="card-body">
            <svg width="100%" height="130" viewBox="0 0 240 130">
              {(['High', 'Medium', 'Low'] as const).map((level, idx) => {
                const count = bugPriorityCounts[level];
                const barH = Math.round((count / maxBar) * 82);
                const x = 35 + idx * 70;
                const y = 100 - barH;
                const color = level === 'High' ? '#ef4444' : level === 'Medium' ? '#F06BC8' : '#A06BFF';
                return (
                  <g key={level}>
                    <rect x={x} y={y} width="34" height={Math.max(4, barH)} rx="4" fill={color} />
                    <text x={x + 17} y={y - 5} textAnchor="middle" fontSize="11" fontWeight="700" fill="var(--text)">
                      {count}
                    </text>
                    <text x={x + 17} y="118" textAnchor="middle" fontSize="11" fill="var(--muted)">
                      {level}
                    </text>
                  </g>
                );
              })}
            </svg>
          </div>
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
