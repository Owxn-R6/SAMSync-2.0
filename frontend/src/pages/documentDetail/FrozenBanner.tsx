import React from 'react';
import { Lock, Unlock } from 'lucide-react';
import type { DocumentSnapshotSummary, SamDocument } from '../../types';
import { lockedLabel } from './shared';

interface Props {
  draft: SamDocument;
  snapshots: DocumentSnapshotSummary[];
  canWrite: boolean;
  /** null while the "why" box is closed. */
  revisionReason: string | null;
  setRevisionReason: (reason: string | null) => void;
  unfreezing: boolean;
  handleUnfreezeRevision: () => Promise<void>;
}

/** Shown on an issued Final: explains the lock and starts a new version. */
export const FrozenBanner: React.FC<Props> = ({
  draft,
  snapshots,
  canWrite,
  revisionReason,
  setRevisionReason,
  unfreezing,
  handleUnfreezeRevision,
}) => (
  <div
    className="alert-info"
    style={{
      display: 'flex',
      alignItems: 'center',
      justifyContent: 'space-between',
      gap: 12,
      marginBottom: 14,
      flexWrap: 'wrap',
    }}
  >
    <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
      <Lock size={16} aria-hidden="true" />
      <span>
        <strong>Issued Final{lockedLabel(snapshots, draft.frozenSnapshotId)}:</strong> locked as the record of what was sent. Changes go into a new version; every issued PDF stays in Version History.
      </span>
    </div>
    {canWrite && revisionReason === null && (
      <button type="button" className="btn btn-primary" onClick={() => setRevisionReason('')}>
        <Unlock size={14} /> Start New Version
      </button>
    )}
    {canWrite && revisionReason !== null && (
      <div style={{ display: 'flex', gap: 8, alignItems: 'flex-end', flexWrap: 'wrap', width: '100%' }}>
        <div className="form-group" style={{ flex: 1, minWidth: 240 }}>
          <label htmlFor="revision-reason">Why is a new version needed?</label>
          <input
            id="revision-reason"
            className="input"
            maxLength={1000}
            value={revisionReason}
            onChange={(e) => setRevisionReason(e.target.value)}
          />
        </div>
        <button
          type="button"
          className="btn btn-primary"
          disabled={unfreezing || !revisionReason.trim()}
          onClick={() => void handleUnfreezeRevision()}
        >
          {unfreezing ? 'Starting...' : 'Start New Version'}
        </button>
        <button type="button" className="btn" onClick={() => setRevisionReason(null)}>
          Cancel
        </button>
      </div>
    )}
  </div>
);
