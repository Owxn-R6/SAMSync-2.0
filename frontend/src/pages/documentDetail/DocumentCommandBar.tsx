import React from 'react';
import { Link } from 'react-router-dom';
import { ArrowLeft, Eye, FileCheck2, FileOutput, Lock, RotateCcw, Save } from 'lucide-react';
import { nextVersionLabel } from '../../data/documentVersions';
import type { DocumentSnapshotSummary, SamDocument } from '../../types';
import { Combobox } from '../../components/Combobox';

interface Props {
  draft: SamDocument;
  isFrozen: boolean;
  dirty: boolean;
  changedElsewhere: boolean;
  savedNotice: boolean;
  change: 'minor' | 'major';
  setChange: (change: 'minor' | 'major') => void;
  canEdit: boolean;
  generatingPdf: 'Draft' | 'Final' | null;
  sowApprovalRequired?: boolean;
  snapshots: DocumentSnapshotSummary[];
  saving: boolean;
  handleOpenPreview: () => void;
  handleGeneratePdf: (status: 'Draft' | 'Final') => Promise<void>;
  handleDiscard: () => void;
  handleSave: () => Promise<void>;
}

/** Breadcrumb, status badges and the generate / discard / save buttons. */
export const DocumentCommandBar: React.FC<Props> = ({
  draft,
  isFrozen,
  dirty,
  changedElsewhere,
  savedNotice,
  change,
  setChange,
  canEdit,
  generatingPdf,
  sowApprovalRequired = false,
  snapshots,
  saving,
  handleOpenPreview,
  handleGeneratePdf,
  handleDiscard,
  handleSave,
}) => (
  <div className="record-command-bar">
    <div className="breadcrumb-row">
      <Link className="breadcrumb-link" to="/documents">
        <ArrowLeft size={15} /> Documents
      </Link>
      <span style={{ color: 'var(--muted)' }}>/</span>
      <h1 style={{ fontSize: 15, margin: 0 }}>{draft.documentName}</h1>
      <span className={`badge ${draft.status === 'Final' ? 'badge-green' : 'badge-amber'}`}>
        {draft.status}
      </span>
      {isFrozen && (
        <span className="badge badge-blue">
          <Lock size={11} style={{ marginRight: 4 }} aria-hidden="true" /> Final Frozen Snapshot
        </span>
      )}
      {dirty && <span className="badge badge-amber">Unsaved Changes</span>}
      {changedElsewhere && (
        <span className="badge badge-red" role="status" title="Someone else or a sync updated this record. Saving will overwrite their change; Discard shows it.">
          Changed elsewhere
        </span>
      )}
      {savedNotice && !dirty && <span className="badge badge-green">Saved</span>}
    </div>
    <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
      <label className="sr-only" htmlFor="version-change">
        Version change
      </label>
      <Combobox
        id="version-change"
        className="input"
        style={{ width: 'auto' }}
        value={change}
        disabled={!canEdit || generatingPdf !== null}
        onChange={(e) => setChange(e.target.value as 'minor' | 'major')}
      >
        <option value="minor">Minor change{nextVersionLabel(snapshots[0], false)}</option>
        <option value="major">Major change{nextVersionLabel(snapshots[0], true)}</option>
      </Combobox>
      <button type="button" className="btn" onClick={handleOpenPreview}>
        <Eye size={14} /> Preview A4
      </button>
      <button
        type="button"
        className="btn"
        disabled={!canEdit || generatingPdf !== null}
        onClick={() => void handleGeneratePdf('Draft')}
      >
        <FileOutput size={14} /> {generatingPdf === 'Draft' ? 'Generating...' : 'Generate Draft PDF'}
      </button>
      <button
        type="button"
        className="btn"
        disabled={!canEdit || generatingPdf !== null || sowApprovalRequired}
        title={sowApprovalRequired ? 'Statements of Work require review approval before being marked Final.' : undefined}
        onClick={() => void handleGeneratePdf('Final')}
      >
        <FileCheck2 size={14} /> {generatingPdf === 'Final' ? 'Freezing...' : 'Generate Final PDF'}
      </button>
      <button type="button" className="btn" disabled={!dirty || isFrozen} onClick={handleDiscard}>
        <RotateCcw size={14} /> Discard
      </button>
      <button
        type="button"
        className="btn btn-primary"
        disabled={!canEdit || !dirty || saving}
        onClick={() => void handleSave()}
      >
        <Save size={14} /> {saving ? 'Saving...' : 'Save'}
      </button>
    </div>
  </div>
);
