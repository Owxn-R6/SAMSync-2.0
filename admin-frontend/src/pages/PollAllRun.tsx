import { X } from 'lucide-react';
import { isActive, PollRun, PollRunItem, summaryOf } from './pollAll';

const PILL: Record<PollRunItem['status'], string> = {
  queued: 'pill-muted',
  running: 'pill-amber',
  succeeded: 'pill-green',
  failed: 'pill-red',
  skipped: 'pill-muted',
};

export function PollAllProgress({ run, names, onClose }: { run: PollRun; names: Record<string, string>; onClose: () => void }) {
  const going = isActive(run);
  return (
    <div className="card" style={{ marginBottom: 16 }} aria-live="polite">
      <div className="card-header" style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 12 }}>
        <div>
          <strong>
            {going ? `Polling all: ${run.done} of ${run.requested} done` : run.status === 'failed' ? 'Poll all stopped' : 'Poll all finished'}
          </strong>
          <div style={{ color: 'var(--muted)', fontSize: 13 }}>
            {going ? 'This carries on if you leave the page.' : run.errorMessage ?? summaryOf(run)} Started by {run.triggeredBy}.
          </div>
        </div>
        {!going && (
          <button aria-label="Close" type="button" className="btn btn-sm" onClick={onClose}>
            <X size={12} />
          </button>
        )}
      </div>
      <progress max={run.requested} value={run.done} style={{ width: '100%' }} aria-label="Poll all progress" />
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              <th>Dataset</th>
              <th>Status</th>
              <th>Records</th>
              <th>Message</th>
            </tr>
          </thead>
          <tbody>
            {run.results.map((r) => (
              <tr key={r.datasetId}>
                <td>{names[r.datasetId] ?? r.datasetKey ?? r.datasetId}</td>
                <td>
                  <span className={`pill ${PILL[r.status]}`}>{r.status}</span>
                </td>
                <td>{r.status === 'succeeded' ? r.polledCount : '—'}</td>
                <td>{r.message ?? ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
