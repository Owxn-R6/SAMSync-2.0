import React from 'react';
import { Eye, RefreshCw } from 'lucide-react';
import { ScaledDocumentPreview } from '../../components/ScaledDocumentPreview';
import { AccountOption, DocumentTemplateSchema } from '../../types';
import { LivePreview } from './useLivePreview';
import { Combobox } from '../../components/Combobox';

interface PreviewPaneProps {
  preview: LivePreview;
  accounts: AccountOption[];
  draftSchema: DocumentTemplateSchema;
}

/** Live split-screen A4 preview of the draft template. */
export const PreviewPane: React.FC<PreviewPaneProps> = ({ preview, accounts, draftSchema }) => {
  const { previewAccountId, setPreviewAccountId, runPreview, previewLoading, previewToc, previewHtml } = preview;
  return (
    <div className="card doc-preview-pane">
      <div className="card-header" style={{ marginBottom: 6 }}>
        <h2 className="card-title">
          <Eye size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
          Live A4 Split-Screen Preview
        </h2>
        <div style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
          <Combobox
            aria-label="Preview customer data"
            value={previewAccountId}
            onChange={(e) => setPreviewAccountId(e.target.value)}
            style={{ width: 190 }}
          >
            <option value="">Sample Telemetry Data</option>
            {accounts.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name}
              </option>
            ))}
          </Combobox>
          <button type="button" className="btn btn-sm" onClick={() => void runPreview()} disabled={previewLoading}>
            <RefreshCw size={12} />
            <span>{previewLoading ? 'Rendering...' : 'Refresh'}</span>
          </button>
        </div>
      </div>

      {previewToc.length > 0 && (
        <div style={{ fontSize: 11.5, color: 'var(--text-secondary)', display: 'flex', flexWrap: 'wrap', gap: 6 }}>
          <span style={{ fontWeight: 600 }}>Auto-TOC ({previewToc.length}):</span>
          {previewToc.map((t) => (
            <span key={t.id} className="pill pill-muted">
              {t.index}. {t.title}
            </span>
          ))}
        </div>
      )}

      <ScaledDocumentPreview
        html={previewHtml || '<html><body><p style="font-family:sans-serif;padding:24px;color:#666;">Select a template to preview A4 output.</p></body></html>'}
        pageSize={draftSchema.pageSettings?.size}
        orientation={draftSchema.pageSettings?.orientation}
        title="Live A4 Document Preview"
      />
    </div>
  );
};
