import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { ConsultancyProject, ConsultancyTask, SupportCase } from '../types';
import { Combobox } from './Combobox';
import { FormDialog } from './FormDialog';

/** Issue #654: a case from a consultancy project, or from one of its tasks. */
export const NewCaseDialog: React.FC<{ project: ConsultancyProject; task?: ConsultancyTask; onClose: () => void }> = ({ project, task, onClose }) => {
  const { addCase } = useSamSyncData();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const [title, setTitle] = useState(task ? `${project.projectName}: ${task.taskName}` : project.projectName);
  const [description, setDescription] = useState(() =>
    [task && `Task "${task.taskName}" (${task.status}) on project "${project.projectName}".`, project.description]
      .filter(Boolean)
      .join('\n\n'));
  const [priority, setPriority] = useState<SupportCase['priority']>('P3');
  const [saving, setSaving] = useState(false);

  const create = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving) return;
    setSaving(true);
    try {
      const created = await addCase({
        id: '', caseNumber: '', serviceNowId: '', accountId: project.accountId, accountName: project.accountName,
        consultancyProjectId: project.id, contactName: '', assignedUser: '', isActive: true, priority, state: 'Open',
        category: '', subcategory: '', shortDescription: title.trim(), description, closeNotes: '',
        openedBySnId: '', openedAt: '', createdOnSn: '', updatedOnSn: '', isVendorCase: false,
      });
      showToast(`Created case ${created.caseNumber}`);
      onClose();
      navigate(`/cases/${created.id}`);
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Unable to create the case.', 'error');
      setSaving(false);
    }
  };

  return (
    <FormDialog title="Create case" onClose={onClose}>
      <form onSubmit={create}>
        <p className="page-desc" style={{ marginTop: 0 }}>
          Customer: <strong>{project.accountName}</strong>. Project: <strong>{project.projectName}</strong>. Nothing is sent to ServiceNow.
        </p>
        <div className="form-grid">
          <div className="form-group full">
            <label htmlFor="new-case-title">Short Description</label>
            <input id="new-case-title" className="input" required value={title} onChange={(e) => setTitle(e.target.value)} />
          </div>
          <div className="form-group full">
            <label htmlFor="new-case-description">Description</label>
            <textarea id="new-case-description" className="textarea" rows={5} value={description} onChange={(e) => setDescription(e.target.value)} />
          </div>
          <div className="form-group">
            <label htmlFor="new-case-priority">Priority</label>
            <Combobox id="new-case-priority" className="select" value={priority} onChange={(e) => setPriority(e.target.value as SupportCase['priority'])}>
              <option value="P1">P1</option>
              <option value="P2">P2</option>
              <option value="P3">P3</option>
              <option value="P4">P4</option>
            </Combobox>
          </div>
        </div>
        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button type="button" className="btn" onClick={onClose}>
            Cancel
          </button>
          <button type="submit" className="btn btn-primary" disabled={saving}>
            {saving ? 'Creating...' : 'Create case'}
          </button>
        </div>
      </form>
    </FormDialog>
  );
};
