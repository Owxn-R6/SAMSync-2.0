import React from 'react';
import { X } from 'lucide-react';
import type { DocumentRecommendation } from '../../types';
import { upsertById, type DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props extends DocTabProps {
  editingRec: DocumentRecommendation;
  setEditingRec: (rec: DocumentRecommendation | null) => void;
}

/** Adds or edits a healthcheck recommendation in the draft. */
export const RecommendationDrawer: React.FC<Props> = ({ draft, canEdit, patch, editingRec, setEditingRec }) => {
  const handleSaveRec = (e: React.FormEvent) => {
    e.preventDefault();
    if (!canEdit) return;
    patch({ recommendations: upsertById(draft.recommendations, editingRec) });
    setEditingRec(null);
  };

  return (
    <div className="overlay" data-dismiss onClick={() => setEditingRec(null)}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>Healthcheck Recommendation</h3>
          <button className="btn-icon" aria-label="Close" onClick={() => setEditingRec(null)}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={handleSaveRec} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            <div className="form-group" style={{ marginBottom: 12 }}>
              <label htmlFor="doc-severity">Severity</label>
              <Combobox id="doc-severity"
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
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="doc-comment">Comment *</label>
              <textarea id="doc-comment"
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
  );
};
