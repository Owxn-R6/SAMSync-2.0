import React from 'react';
import { Pencil, Plus } from 'lucide-react';
import type { DocumentRecommendation, SamDocument } from '../../types';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  setEditingRec: (rec: DocumentRecommendation) => void;
}

/** Healthcheck recommendations; editing happens in RecommendationDrawer. */
export const AdviceTab: React.FC<Props> = ({ draft, canEdit, setEditingRec }) => (
  <div className="card">
    <div className="card-header">
      <h3>Healthcheck Recommendations ({draft.recommendations.length})</h3>
      {canEdit && (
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
            {canEdit && <th>Action</th>}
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
              {canEdit && (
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
);
