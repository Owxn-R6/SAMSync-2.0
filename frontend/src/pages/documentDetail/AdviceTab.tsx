import React, { useEffect, useState } from 'react';
import { Pencil, Plus, Send } from 'lucide-react';
import type { DocumentRecommendation, SamDocument } from '../../types';
import { apiJson } from '../../api/client';
import { useRole } from '../../auth/RoleContext';
import { AdviceCaseDialog } from './AdviceCaseDialog';
import { isSaved, statusLabel, type AdviceCases } from './adviceCase';
import { formatDate } from '../../utils/localDate';

interface Props {
  draft: SamDocument;
  canEdit: boolean;
  dirty?: boolean;
  setEditingRec: (rec: DocumentRecommendation) => void;
}

/** Healthcheck recommendations; editing happens in RecommendationDrawer. Each saved item can have a ServiceNow case request (issue #434). */
export const AdviceTab: React.FC<Props> = ({ draft, canEdit, dirty = false, setEditingRec }) => {
  const { can, role } = useRole();
  const canRaise = can('cases:write');
  const [cases, setCases] = useState<AdviceCases | null>(null);
  const [raising, setRaising] = useState<DocumentRecommendation | null>(null);
  // Saving the document gives its items new ids, so the statuses are read again
  const recIds = draft.recommendations.map((r) => r.id).join(',');

  useEffect(() => {
    let live = true;
    apiJson<AdviceCases>(`/documents/${encodeURIComponent(draft.id)}/advice-cases`, role)
      .then((c) => live && setCases(Array.isArray(c?.items) ? c : null))
      .catch(() => live && setCases(null));
    return () => {
      live = false;
    };
  }, [draft.id, recIds, role]);

  const statusFor = (rec: DocumentRecommendation) => cases?.items.find((i) => i.recommendationId === rec.id);

  return (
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
              <th>Case</th>
              {canEdit && <th>Action</th>}
            </tr>
          </thead>
          <tbody>
            {draft.recommendations.map((r) => {
              const status = statusFor(r);
              return (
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
                  <td>
                    {status ? (
                      <span className="badge badge-gray" title={`By ${status.raisedBy || 'unknown'} on ${formatDate(status.raisedAt)}. Nothing has been sent to ServiceNow.`}>
                        {statusLabel(status.status)}
                      </span>
                    ) : (
                      canRaise && (
                        <button
                          className="btn"
                          style={{ padding: '3px 8px', fontSize: 12 }}
                          disabled={dirty || !isSaved(r) || !cases}
                          title={dirty || !isSaved(r) ? 'Save the document first.' : 'Draft a ServiceNow case for this advice. Nothing is sent.'}
                          onClick={() => setRaising(r)}
                        >
                          <Send size={12} /> Create case
                        </button>
                      )
                    )}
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
              );
            })}
          </tbody>
        </table>
      </div>
      {raising && cases && (
        <AdviceCaseDialog
          documentId={draft.id}
          documentName={draft.documentName}
          rec={raising}
          customer={cases.customer}
          serviceNowAccount={cases.serviceNowAccount}
          onClose={() => setRaising(null)}
          onRaised={(status) => {
            setCases((c) => (c ? { ...c, items: [...c.items.filter((i) => i.recommendationId !== status.recommendationId), status] } : c));
            setRaising(null);
          }}
        />
      )}
    </div>
  );
};
