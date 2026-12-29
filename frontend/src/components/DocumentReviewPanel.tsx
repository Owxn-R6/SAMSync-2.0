import React, { useCallback, useEffect, useState } from 'react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { DocumentReview } from '../types';
import { formatDate } from '../utils/localDate';

interface HistoryEntry {
  action: string;
  by: string | null;
  at: string;
  note: string | null;
}

const ACTION_LABEL: Record<string, string> = {
  DocumentSubmittedForReview: 'Submitted for review',
  DocumentApproved: 'Approved and signed off',
  DocumentReturnedFromReview: 'Returned with changes',
  DocumentRevisionUnfrozen: 'New revision started',
};
const STATUS_BADGE: Record<string, string> = {
  'In review': 'badge-amber',
  'Changes requested': 'badge-red',
  Approved: 'badge-green',
};

/**
 * Issue #137: the document's review state, sign-off and history. The author submits the latest generated version;
 * a Lead or Admin approves it (freezing that version) or returns it with notes. The API refuses anyone reviewing
 * their own document.
 */
export const DocumentReviewPanel: React.FC<{
  documentId: string;
  review?: DocumentReview | null;
  frozen: boolean;
  canWrite: boolean;
  onChanged: () => Promise<void> | void;
}> = ({ documentId, review, frozen, canWrite, onChanged }) => {
  const { role } = useRole();
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [history, setHistory] = useState<HistoryEntry[]>([]);
  const isReviewer = role === 'Admin' || role === 'Lead';
  const status = review?.status;

  const loadHistory = useCallback(async () => {
    try {
      const rows = await apiJson<HistoryEntry[]>(`/documents/${encodeURIComponent(documentId)}/review/history`, role);
      setHistory(Array.isArray(rows) ? rows : []);
    } catch {
      setHistory([]);
    }
  }, [documentId, role]);

  useEffect(() => {
    let cancelled = false;
    apiJson<HistoryEntry[]>(`/documents/${encodeURIComponent(documentId)}/review/history`, role)
      .then((rows) => !cancelled && setHistory(Array.isArray(rows) ? rows : []))
      .catch(() => !cancelled && setHistory([]));
    return () => {
      cancelled = true;
    };
  }, [documentId, role, status]);

  const act = async (step: 'submit' | 'approve' | 'return') => {
    setBusy(true);
    setError('');
    try {
      await apiJson(`/documents/${encodeURIComponent(documentId)}/review/${step}`, role, {
        method: 'POST',
        body: JSON.stringify({ note }),
      });
      setNote('');
      await onChanged();
      await loadHistory();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const canSubmit = canWrite && !frozen && status !== 'In review';
  const canDecide = canWrite && isReviewer && status === 'In review';

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <h3>Review &amp; sign-off</h3>
        <span className={`badge ${status ? STATUS_BADGE[status] : 'badge-gray'}`}>{status ?? 'Not submitted'}</span>
      </div>
      <div className="card-body">
        {status === 'Approved' && review?.reviewedBy && (
          <p>
            Signed off by <strong>{review.reviewedBy}</strong> on {formatDate(review.reviewedAt)}.
          </p>
        )}
        {status === 'In review' && (
          <p>
            Submitted by {review?.submittedBy ?? 'unknown'} on {formatDate(review?.submittedAt)}. Editing is paused until a Lead or
            Admin approves or returns it.
          </p>
        )}
        {review?.note && status !== 'In review' && (
          <p>
            <strong>Reviewer note:</strong> {review.note}
          </p>
        )}
        {(canSubmit || canDecide) && (
          <div className="form-group full">
            <label htmlFor="review-note">{canDecide ? 'Note for the author' : 'Note for the reviewer (optional)'}</label>
            <textarea
              id="review-note"
              className="input"
              rows={2}
              maxLength={2000}
              value={note}
              onChange={(e) => setNote(e.target.value)}
            />
          </div>
        )}
        <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
          {canSubmit && (
            <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void act('submit')}>
              Submit latest version for review
            </button>
          )}
          {canDecide && (
            <>
              <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void act('approve')}>
                Approve and sign off
              </button>
              <button type="button" className="btn" disabled={busy || !note.trim()} onClick={() => void act('return')}>
                Return with changes
              </button>
            </>
          )}
        </div>
        {error && (
          <p role="alert" className="form-error">
            {error}
          </p>
        )}
        {history.length > 0 && (
          <ul style={{ marginTop: 12, paddingLeft: 18, fontSize: 12.5 }}>
            {history.map((h) => (
              <li key={`${h.action}-${h.at}`}>
                {ACTION_LABEL[h.action] ?? h.action} by {h.by ?? 'unknown'} on {formatDate(h.at)}
                {h.note ? `: ${h.note}` : ''}
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
};
