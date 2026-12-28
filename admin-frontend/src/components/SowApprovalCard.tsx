import React, { useEffect, useState } from 'react';
import { adminApi } from '../api/adminApi';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';

interface EligibleApprover {
  id: string;
  fullName: string;
  email: string;
  role: string;
}

interface SowApprovalState {
  available: boolean;
  requireApprovalForFinal: boolean;
  designatedApproverUserIds: string[];
  eligibleApprovers: EligibleApprover[];
}

/** Issue #202: configurable review policy and designated approvers for Statements of Work. */
export const SowApprovalCard: React.FC = () => {
  const [state, setState] = useState<SowApprovalState | null>(null);
  const [requireApproval, setRequireApproval] = useState(false);
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [saving, setSaving] = useState(false);
  const [saved, setSaved] = useState(false);
  const [error, setError] = useState('');

  const load = () =>
    adminApi
      .get<SowApprovalState>('/api/sow-approval')
      .then((s) => {
        setState(s);
        setRequireApproval(Boolean(s.requireApprovalForFinal));
        setSelectedIds(Array.isArray(s.designatedApproverUserIds) ? s.designatedApproverUserIds : []);
      })
      .catch((e: Error) => setError(e.message));

  useEffect(() => {
    void load();
  }, []);

  const toggleApprover = (id: string) => {
    setSaved(false);
    setSelectedIds((prev) => (prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]));
  };

  const save = async () => {
    setSaving(true);
    setSaved(false);
    setError('');
    try {
      await adminApi.put('/api/sow-approval', {
        requireApprovalForFinal: requireApproval,
        designatedApproverUserIds: selectedIds,
      });
      await load();
      setSaved(true);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  const sortedSelected = [...selectedIds].sort();
  const sortedSaved = [...(state?.designatedApproverUserIds ?? [])].sort();
  const changed =
    Boolean(state?.available) &&
    (requireApproval !== state?.requireApprovalForFinal ||
      JSON.stringify(sortedSelected) !== JSON.stringify(sortedSaved));
  useUnsavedWarning(changed);

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header" style={{ marginBottom: 8 }}>
        <h2 className="card-title">Statement of Work approval</h2>
        {state?.available && (
          <span className={`pill ${state.requireApprovalForFinal ? 'pill-green' : 'pill-amber'}`}>
            {state.requireApprovalForFinal ? 'Approval required' : 'Optional'}
          </span>
        )}
      </div>
      {state && !state.available ? (
        <p>Statement of Work approval settings need the PostgreSQL database.</p>
      ) : (
        <>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 10 }}>
            <input
              type="checkbox"
              checked={requireApproval}
              disabled={!state || saving}
              onChange={(e) => {
                setSaved(false);
                setRequireApproval(e.target.checked);
              }}
            />
            <span>Require review approval before a Statement of Work can be marked Final</span>
          </label>
          <fieldset style={{ border: 0, padding: 0, margin: '0 0 10px' }}>
            <legend style={{ fontWeight: 600, marginBottom: 4 }}>Designated SOW approvers</legend>
            <p style={{ margin: '0 0 6px', color: 'var(--muted)', fontSize: 12.5 }}>
              Leave unticked to allow any Lead or Admin other than the author.
            </p>
            {state && state.eligibleApprovers.length === 0 ? (
              <p style={{ margin: 0, color: 'var(--muted)', fontSize: 12.5 }}>No active Lead or Admin users found.</p>
            ) : (
              state?.eligibleApprovers.map((u) => (
                <label key={u.id} style={{ display: 'flex', alignItems: 'center', gap: 8, marginBottom: 4 }}>
                  <input
                    type="checkbox"
                    checked={selectedIds.includes(u.id)}
                    disabled={saving}
                    onChange={() => toggleApprover(u.id)}
                  />
                  <span>
                    {u.fullName} ({u.role})
                  </span>
                </label>
              ))
            )}
          </fieldset>
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <button type="button" className="btn btn-primary" disabled={!changed || saving} onClick={() => void save()}>
              {saving ? 'Saving…' : 'Save'}
            </button>
            {saved && !changed && (
              <span role="status" style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                Saved
              </span>
            )}
          </div>
        </>
      )}
      {error && (
        <p role="alert" style={{ color: 'var(--danger, #b91c1c)' }}>
          {error}
        </p>
      )}
    </div>
  );
};
