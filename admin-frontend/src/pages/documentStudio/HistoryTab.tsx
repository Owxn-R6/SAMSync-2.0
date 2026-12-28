import React from 'react';
import { Download, RefreshCw } from 'lucide-react';
import { adminApi, ApiError } from '../../api/adminApi';
import { DocumentHistoryResponse } from '../../types';
import { formatBytes, triggerBlobDownload } from './studioModel';
import { appLabel } from '../../utils/appLabel';

interface HistoryTabProps {
  history: DocumentHistoryResponse;
  refreshHistory: () => Promise<void>;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

/** Immutable document snapshots (with PDF download) and the generated files queue. */
export const HistoryTab: React.FC<HistoryTabProps> = ({ history, refreshHistory, onToast }) => {
  const handleDownloadSnapshotPdf = async (snapshotId: string, title: string, version: number) => {
    try {
      const blob = await adminApi.getBlob(`/api/document-studio/snapshots/${snapshotId}/pdf`);
      const safeName = title.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '') || 'snapshot';
      triggerBlobDownload(blob, `${safeName}-v${version}.pdf`);
      onToast('Downloaded snapshot PDF');
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Snapshot PDF download failed.', 'error');
    }
  };

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      <div className="card">
        <div className="card-header">
          <h2 className="card-title">Immutable Document Snapshots ({history.snapshots.length})</h2>
          <button type="button" className="btn btn-sm" onClick={() => void refreshHistory()}>
            <RefreshCw size={12} />
            <span>Refresh</span>
          </button>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Title</th>
                <th>Source</th>
                <th>Customer</th>
                <th>Template</th>
                <th>Version</th>
                <th>Status</th>
                <th>Size</th>
                <th>Created</th>
                <th>PDF</th>
              </tr>
            </thead>
            <tbody>
              {history.snapshots.map((s) => (
                <tr key={s.id}>
                  <td>
                    <strong>{s.title}</strong>
                  </td>
                  <td>
                    <span className="pill pill-info">{appLabel(s.sourceApp)}</span>
                  </td>
                  <td>{s.accountName || '—'}</td>
                  <td>{s.templateName ? `${s.templateName} (v${s.templateVersion})` : '—'}</td>
                  <td className="mono">v{s.versionNumber}</td>
                  <td>
                    <span className={`pill ${s.status === 'Final' ? 'pill-green' : 'pill-amber'}`}>
                      {s.status}
                      {s.isFrozen ? ' · Frozen' : ''}
                    </span>
                  </td>
                  <td className="mono">{formatBytes(s.pdfSizeBytes)}</td>
                  <td style={{ fontSize: 12, color: 'var(--muted)' }}>
                    {new Date(s.createdAt).toLocaleString()}
                  </td>
                  <td>
                    <button
                      type="button"
                      className="btn btn-sm"
                      onClick={() => void handleDownloadSnapshotPdf(s.id, s.title, s.versionNumber)}
                    >
                      <Download size={12} />
                      <span>PDF</span>
                    </button>
                  </td>
                </tr>
              ))}
              {history.snapshots.length === 0 && (
                <tr>
                  <td colSpan={9} style={{ textAlign: 'center', color: 'var(--muted)' }}>
                    No document snapshots recorded yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h2 className="card-title">Generated Files Queue & Blobs ({history.generatedFiles.length})</h2>
        </div>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Source App</th>
                <th>Artifact Type</th>
                <th>Customer</th>
                <th>Status</th>
                <th>Blob URI</th>
                <th>Requested</th>
              </tr>
            </thead>
            <tbody>
              {history.generatedFiles.map((g) => (
                <tr key={g.id}>
                  <td>
                    <span className="pill pill-info">{appLabel(g.sourceApp)}</span>
                  </td>
                  <td className="mono">{g.artifactType}</td>
                  <td>{g.accountName || '—'}</td>
                  <td>
                    <span
                      className={`pill ${
                        g.status === 'Completed' || g.status === 'Succeeded' ? 'pill-green' : 'pill-amber'
                      }`}
                    >
                      {g.status} ({g.progressPct}%)
                    </span>
                  </td>
                  <td className="mono" style={{ fontSize: 11.5 }}>
                    {g.blobUri || '—'}
                  </td>
                  <td style={{ fontSize: 12, color: 'var(--muted)' }}>
                    {new Date(g.requestedAt).toLocaleString()}
                  </td>
                </tr>
              ))}
              {history.generatedFiles.length === 0 && (
                <tr>
                  <td colSpan={6} style={{ textAlign: 'center', color: 'var(--muted)' }}>
                    No generated files recorded yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
