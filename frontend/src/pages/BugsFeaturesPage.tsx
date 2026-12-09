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

  const sevDot = (s: 'Low' | 'Medium' | 'High') =>
    s === 'High' ? 'dot-red' : s === 'Medium' ? 'dot-amber' : 'dot-muted';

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

  const maxCount = Math.max(
    1,
    bugPriorityCounts.High,
    bugPriorityCounts.Medium,
    bugPriorityCounts.Low,
    featurePriorityCounts.High,
    featurePriorityCounts.Medium,
    featurePriorityCounts.Low
  );

  const totalItems = bugs.length + features.length;
  const bugSharePct = totalItems > 0 ? Math.round((bugs.length / totalItems) * 100) : 0;
  const highPriorityTotal = bugPriorityCounts.High + featurePriorityCounts.High;

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Bugs and feature requests</h1>
          <p className="page-desc">
            Track platform defects and enhancement requests by priority
          </p>
        </div>
        <button
          type="button"
          className="btn btn-primary"
          disabled={!can('bugs:write')}
          onClick={() => setShowCreate(true)}
        >
          <Plus size={16} strokeWidth={1.5} aria-hidden="true" />
          <span>Log {tab === 'bugs' ? 'bug' : 'feature'}</span>
        </button>
      </div>

      <div className="analytics-grid">
        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <h2>Priority breakdown</h2>
            <div className="chart-legend">
              <span className="chart-legend-item">
                <span className="chart-swatch" style={{ background: 'var(--accent)' }} />
                <span>Bugs</span>
              </span>
              <span className="chart-legend-item">
                <span className="chart-swatch" style={{ background: 'var(--text-secondary)' }} />
                <span>Feature requests</span>
              </span>
            </div>
          </div>
          <div className="card-body">
            <svg width="100%" height="184" viewBox="0 0 560 184" role="img" aria-label="Bugs and feature requests by priority">
              {[0.25, 0.5, 0.75, 1].map((step) => {
                const x = Math.round(92 + step * 412);
                return (
                  <line
                    key={step}
                    x1={x}
                    y1={12}
                    x2={x}
                    y2={164}
                    stroke="var(--border)"
                    strokeWidth="1"
                  />
                );
              })}
              <line x1="92" y1="12" x2="92" y2="164" stroke="var(--border-strong)" strokeWidth="1" />

              {(['High', 'Medium', 'Low'] as const).map((level, idx) => {
                const bCount = bugPriorityCounts[level];
                const fCount = featurePriorityCounts[level];
                const bWidth = bCount > 0 ? Math.max(8, Math.round((bCount / maxCount) * 412)) : 0;
                const fWidth = fCount > 0 ? Math.max(8, Math.round((fCount / maxCount) * 412)) : 0;
                const yBase = 20 + idx * 52;

                return (
                  <g key={level}>
                    <text
                      x="0"
                      y={yBase + 17}
                      fontSize="12"
                      fontWeight="500"
                      fill="var(--text-secondary)"
                    >
                      {level}
                    </text>

                    <rect
                      x="92"
                      y={yBase}
                      width={bWidth}
                      height="14"
                      rx="3"
                      fill="var(--accent)"
                    />
                    <text
                      x={98 + bWidth}
                      y={yBase + 11}
                      fontSize="11.5"
                      fontFamily="'IBM Plex Mono', Consolas, monospace"
                      fill="var(--muted)"
                    >
                      {bCount}
                    </text>

                    <rect
                      x="92"
                      y={yBase + 18}
                      width={fWidth}
                      height="14"
                      rx="3"
                      fill="var(--text-secondary)"
                    />
                    <text
                      x={98 + fWidth}
                      y={yBase + 29}
                      fontSize="11.5"
                      fontFamily="'IBM Plex Mono', Consolas, monospace"
                      fill="var(--muted)"
                    >
                      {fCount}
                    </text>
                  </g>
                );
              })}
            </svg>
          </div>
        </div>

        <div className="card" style={{ marginBottom: 0 }}>
          <div className="card-header">
            <h2>Queue summary</h2>
          </div>
          <div className="card-body">
            <div className="queue-summary-stack">
              <div>
                <div style={{ fontSize: 12, color: 'var(--muted)', fontWeight: 500 }}>
                  Total tracked items
                </div>
                <div className="kpi-value" style={{ marginTop: 6 }}>
                  {totalItems}
                </div>
                <div className="queue-ratio-track" style={{ marginTop: 12 }} aria-hidden="true">
                  <div className="queue-ratio-bugs" style={{ width: `${bugSharePct}%` }} />
                </div>
              </div>

              <div className="queue-metric-list">
                <div className="queue-metric-row">
                  <span className="status-inline">
                    <span className="status-dot dot-accent" aria-hidden="true" />
                    <span>Open bugs</span>
                  </span>
                  <span className="mono-id" style={{ color: 'var(--text)' }}>
                    {bugs.length} ({bugSharePct}%)
                  </span>
                </div>
                <div className="queue-metric-row">
                  <span className="status-inline">
                    <span className="status-dot dot-muted" aria-hidden="true" />
                    <span>Feature requests</span>
                  </span>
                  <span className="mono-id" style={{ color: 'var(--text)' }}>
                    {features.length} ({100 - bugSharePct}%)
                  </span>
                </div>
                <div className="queue-metric-row">
                  <span className="status-inline">
                    <span className={`status-dot ${highPriorityTotal > 0 ? 'dot-red' : 'dot-green'}`} aria-hidden="true" />
                    <span>High priority</span>
                  </span>
                  <span className="mono-id" style={{ color: 'var(--text)' }}>
                    {highPriorityTotal}
                  </span>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="tabs">
            <button
              type="button"
              className={`tab-btn ${tab === 'bugs' ? 'active' : ''}`}
              onClick={() => setTab('bugs')}
            >
              Bugs ({bugs.length})
            </button>
            <button
              type="button"
              className={`tab-btn ${tab === 'features' ? 'active' : ''}`}
              onClick={() => setTab('features')}
            >
              Feature requests ({features.length})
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
                    <th>Logged by</th>
                    <th>Date</th>
                  </tr>
                </thead>
                <tbody>
                  {bugs.map((b) => (
                    <tr key={b.id}>
                      <td>
                        <div style={{ fontWeight: 500 }}>{b.title}</div>
                        <div style={{ fontSize: 12, color: 'var(--muted)' }}>{b.description}</div>
                      </td>
                      <td>
                        <span className="status-inline">
                          <span className={`status-dot ${sevDot(b.severity)}`} aria-hidden="true" />
                          <span>{b.severity}</span>
                        </span>
                      </td>
                      <td style={{ color: b.repeatable ? 'var(--text)' : 'var(--muted)' }}>
                        {b.repeatable ? 'Yes' : 'No'}
                      </td>
                      <td>{b.createdBy}</td>
                      <td className="mono-id">{b.createdOn}</td>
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
                    <th>Feature title</th>
                    <th>Priority</th>
                    <th>Requested by</th>
                    <th>Date</th>
                  </tr>
                </thead>
                <tbody>
                  {features.map((f) => (
                    <tr key={f.id}>
                      <td>
                        <div style={{ fontWeight: 500 }}>{f.title}</div>
                        <div style={{ fontSize: 12, color: 'var(--muted)' }}>{f.description}</div>
                      </td>
                      <td>
                        <span className="status-inline">
                          <span className={`status-dot ${sevDot(f.priority)}`} aria-hidden="true" />
                          <span>{f.priority}</span>
                        </span>
                      </td>
                      <td>{f.requestedBy}</td>
                      <td className="mono-id">{f.createdOn}</td>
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
          <div className="modal" role="dialog" aria-modal="true" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h3>{tab === 'bugs' ? 'Log bug report' : 'Submit feature request'}</h3>
              <button type="button" className="btn-icon" aria-label="Close modal" onClick={() => setShowCreate(false)}>
                <X size={16} strokeWidth={1.5} />
              </button>
            </div>
            <form onSubmit={handleSubmit}>
              <div className="modal-body">
                <div className="form-grid">
                  <div className="form-group full">
                    <label>Title</label>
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
                      <label className="auth-check">
                        <input
                          type="checkbox"
                          checked={repeatable}
                          onChange={(e) => setRepeatable(e.target.checked)}
                        />
                        <span>Repeatable</span>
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
