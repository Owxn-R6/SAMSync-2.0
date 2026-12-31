import React from 'react';
import { Eye, FileCheck2, FileOutput, RefreshCw } from 'lucide-react';
import { ScaledDocumentPreview } from '../../components/ScaledDocumentPreview';
import type { DocumentPreviewResponse, PublishedTemplateSummary, SamDocument } from '../../types';
import type { DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

interface Props extends DocTabProps {
  templates: PublishedTemplateSummary[];
  preview: DocumentPreviewResponse | null;
  previewLoading: boolean;
  loadPreview: (overrideTemplateId?: string | null) => Promise<void>;
  generatingPdf: 'Draft' | 'Final' | null;
  sowApprovalRequired?: boolean;
  handleGeneratePdf: (status: 'Draft' | 'Final') => Promise<void>;
}

/** The rendered A4 preview with its table of contents. */
export const PreviewTab: React.FC<Props> = ({
  draft,
  canEdit,
  patch,
  templates,
  preview,
  previewLoading,
  loadPreview,
  generatingPdf,
  sowApprovalRequired = false,
  handleGeneratePdf,
}) => {
  // A Statement of Work's questions come in plain words, in issueBlockers
  const missingFields = (preview?.missingFields ?? []).filter((f) => !preview?.issueBlockers || !f.startsWith('answers.'));
  return (
  <div>
    <div className="card">
      <div className="card-header">
        <h3>Live A4 Document Preview</h3>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
          <Combobox
            className="select"
            aria-label="Preview Template Picker"
            style={{ minWidth: 230 }}
            disabled={!canEdit}
            value={draft.templateId ?? ''}
            onChange={(e) => {
              const nextId = e.target.value || null;
              const tpl = templates.find((t) => t.id === nextId);
              patch({
                templateId: nextId,
                ...(tpl ? { format: tpl.documentType as SamDocument['format'] } : {}),
              });
              void loadPreview(nextId);
            }}
          >
            <option value="">Auto-match ({draft.format})</option>
            {templates.map((tpl) => (
              <option key={tpl.id} value={tpl.id}>
                {tpl.name} (v{tpl.version})
              </option>
            ))}
          </Combobox>
          <button
            type="button"
            className="btn"
            disabled={previewLoading}
            onClick={() => void loadPreview()}
          >
            <RefreshCw size={14} /> {previewLoading ? 'Rendering...' : 'Refresh Preview'}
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
            className="btn btn-primary"
            disabled={!canEdit || generatingPdf !== null || sowApprovalRequired}
            title={sowApprovalRequired ? 'Statements of Work require review approval before being marked Final.' : undefined}
            onClick={() => void handleGeneratePdf('Final')}
          >
            <FileCheck2 size={14} /> {generatingPdf === 'Final' ? 'Freezing...' : 'Generate Final PDF'}
          </button>
        </div>
      </div>
      <div className="card-body">
        {missingFields.length > 0 && (
          <div className="alert-info" style={{ marginBottom: 12 }}>
            <strong>Unpopulated placeholders ({missingFields.length}):</strong>{' '}
            {missingFields.slice(0, 8).join(', ')}
            {missingFields.length > 8 ? ` (+${missingFields.length - 8} more)` : ''}
          </div>
        )}

        {(preview?.issueBlockers?.length ?? 0) > 0 && (
          <div className="alert-info" role="status" style={{ marginBottom: 12 }}>
            <strong>Can't be issued yet. Still to fill in:</strong> {preview?.issueBlockers?.join('; ')}
          </div>
        )}

        {(preview?.legalReview?.length ?? 0) > 0 && (
          <details style={{ marginBottom: 12, fontSize: 12.5 }}>
            <summary>
              <span className="badge badge-amber">Needs legal review</span> {preview?.legalReview?.length} clauses
            </summary>
            <ul>
              {preview?.legalReview?.map((c) => (
                <li key={c.id}>
                  <strong>
                    {c.section} ({c.id}):
                  </strong>{' '}
                  {c.text}
                </li>
              ))}
            </ul>
          </details>
        )}

        {preview ? (
          <div className="doc-preview-grid">
            <div className="card" style={{ margin: 0 }}>
              <div className="card-header">
                <h3 style={{ fontSize: 13.5 }}>Table of Contents ({preview.tocEntries.length})</h3>
              </div>
              <div className="card-body" style={{ padding: 10 }}>
                <div style={{ fontSize: 12, color: 'var(--muted)', marginBottom: 8 }}>
                  Template: <strong>{preview.templateName}</strong>
                </div>
                {preview.tocEntries.length === 0 ? (
                  <p style={{ fontSize: 12.5, color: 'var(--muted)', margin: 0 }}>
                    No TOC entries visible for current module toggles.
                  </p>
                ) : (
                  <ol style={{ margin: 0, paddingLeft: 18, fontSize: 12.5, lineHeight: 1.65 }}>
                    {preview.tocEntries.map((entry) => (
                      <li key={entry.id}>{entry.title}</li>
                    ))}
                  </ol>
                )}
              </div>
            </div>
            <ScaledDocumentPreview
              html={preview.renderedHtml}
              title="A4 Document Preview"
            />
          </div>
        ) : (
          <div className="empty-state">
            <Eye size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
            <p>
              {previewLoading
                ? 'Rendering A4 print HTML preview...'
                : 'Click "Refresh Preview" to render the live A4 document preview.'}
            </p>
          </div>
        )}
      </div>
    </div>
  </div>
  );
};
