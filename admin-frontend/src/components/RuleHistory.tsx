import React, { useEffect, useState } from 'react';
import { X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { AutomationJobRun, AutomationRule } from '../types';

export const RuleHistory: React.FC<{ rule: AutomationRule; onClose: () => void }> = ({ rule, onClose }) => {
  const [runs, setRuns] = useState<AutomationJobRun[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    adminApi.get<AutomationJobRun[]>(`/api/automation/rules/${rule.id}/runs`)
      .then(setRuns)
      .catch((err) => setError(err instanceof ApiError ? err.message : 'Failed to load the run history.'));
  }, [rule.id]);

  return (
    <div className="modal-backdrop">
      <div className="modal modal-wide" role="dialog" aria-modal="true" aria-labelledby="rule-history-title">
        <div className="modal-header">
          <h2 id="rule-history-title">Run history: {rule.name}</h2>
          <button type="button" className="btn btn-sm" onClick={onClose} aria-label="Close"><X size={14} /></button>
        </div>
        {error && <div className="banner banner-warn" role="alert">{error}</div>}
        {!error && !runs && <p>Loading runs...</p>}
        {runs && !runs.length && <p>This rule has not run yet.</p>}
        {runs && runs.length > 0 && (
          <div className="table-wrap">
            <table>
              <thead>
                <tr><th>Started</th><th>Trigger</th><th>Status</th><th>Summary</th></tr>
              </thead>
              <tbody>
                {runs.map((run) => (
                  <tr key={run.id}>
                    <td className="mono">{new Date(run.startedAt).toLocaleString()}</td>
                    <td>{run.triggerSource}</td>
                    <td><span className={`pill ${run.status === 'Succeeded' ? 'pill-green' : 'pill-amber'}`}>{run.status}</span></td>
                    <td className="mono" style={{ fontSize: 12 }}>{run.summaryJson}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
};
