import React, { useEffect, useState } from 'react';
import { Plus } from 'lucide-react';
import { apiJson } from '../../api/client';
import { useRole } from '../../auth/RoleContext';
import type { SowDetail } from '../../components/SowCard';
import { asDays, daysText } from '../../components/sowHours';
import type { DocumentProjectTask } from '../../types';
import type { DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props extends DocTabProps {
  // Held by the page so a half-typed task survives a tab switch
  newTaskName: string;
  setNewTaskName: (name: string) => void;
}

/** Sign-off details and the document's project tasks. */
export const SignOffTab: React.FC<Props> = ({ draft, canEdit, patch, newTaskName, setNewTaskName }) => {
  const { role } = useRole();
  const [sow, setSow] = useState<{ projectId: string; hours: number }>();
  useEffect(() => {
    const projectId = draft.projectId;
    if (!projectId) return;
    void apiJson<SowDetail>(`/consultancy/${encodeURIComponent(projectId)}/sow`, role)
      .then((d) => setSow({ projectId, hours: d?.state && d.state !== 'None' ? d.totalHours ?? 0 : 0 }))
      .catch(() => {});
  }, [draft.projectId, role]);
  const sowHours = sow && sow.projectId === draft.projectId ? sow.hours : 0;

  const handleAddProjectTask = (e: React.FormEvent) => {
    e.preventDefault();
    if (!newTaskName.trim() || !canEdit) return;
    const item: DocumentProjectTask = {
      id: `pt-${Date.now()}`,
      taskName: newTaskName.trim(),
      version: 'v1.0',
      taskStatus: 'New',
    };
    patch({ projectTasks: [...draft.projectTasks, item] });
    setNewTaskName('');
  };

  return (
    <div>
      <div className="card">
        <div className="card-header">
          <h3>Sign-Off Details</h3>
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group">
              <label htmlFor="doc-order-ref">Order Ref</label>
              <input id="doc-order-ref"
                className="input"
                disabled={!canEdit}
                value={draft.orderReference}
                onChange={(e) => patch({ orderReference: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-po-number">PO Number</label>
              <input id="doc-po-number"
                className="input"
                disabled={!canEdit}
                value={draft.purchaseOrderNumber}
                onChange={(e) => patch({ purchaseOrderNumber: e.target.value })}
              />
            </div>
            <div className="form-group full">
              <label htmlFor="doc-name-of-scope-of-work">Name of Scope of Work</label>
              <input id="doc-name-of-scope-of-work"
                className="input"
                disabled={!canEdit}
                value={draft.scopeOfWorkName}
                onChange={(e) => patch({ scopeOfWorkName: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-number-of-days-in-hours">Number of Days (In Hours)</label>
              <input id="doc-number-of-days-in-hours"
                className="input"
                type="number"
                step="0.01"
                disabled={!canEdit}
                value={draft.daysInBusinessHours}
                onChange={(e) => patch({ daysInBusinessHours: Number(e.target.value) })}
              />
              {sowHours > 0 && (
                <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginTop: 4 }}>
                  <span id="doc-sow-total">The project&apos;s SOW totals {daysText(sowHours)}.</span>
                  {canEdit && draft.daysInBusinessHours !== asDays(sowHours) && (
                    <button type="button" className="btn" aria-describedby="doc-sow-total" onClick={() => patch({ daysInBusinessHours: asDays(sowHours) })}>
                      Use this
                    </button>
                  )}
                </div>
              )}
            </div>
            <div className="form-group">
              <label htmlFor="doc-number-of-days-out-of-hours">Number of Days (Out of Hours)</label>
              <input id="doc-number-of-days-out-of-hours"
                className="input"
                type="number"
                step="0.5"
                disabled={!canEdit}
                value={draft.daysOutOfHours}
                onChange={(e) => patch({ daysOutOfHours: Number(e.target.value) })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="doc-consultancy-days-computed">Consultancy Days (Computed)</label>
              <input id="doc-consultancy-days-computed" className="input" disabled value={draft.totalConsultancyDays} />
            </div>
            <div className="form-group full">
              <label htmlFor="doc-details-of-work">Details of Work</label>
              <textarea id="doc-details-of-work"
                className="textarea"
                rows={3}
                disabled={!canEdit}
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
          {canEdit && (
            <form onSubmit={handleAddProjectTask} style={{ display: 'flex', gap: 10, marginBottom: 12 }}>
              <input aria-label="New document task"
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
                    <Combobox aria-label="Task status"
                      className="select"
                      disabled={!canEdit}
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
                    </Combobox>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
