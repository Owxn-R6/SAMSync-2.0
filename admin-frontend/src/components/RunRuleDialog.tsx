import React, { useState } from 'react';
import { X } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { AutomationRule } from '../types';

interface PreviewStep {
  action: string;
  summary: string;
  items: string[];
}

interface Props {
  rule: AutomationRule;
  onClose: () => void;
  onRan: () => void;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

/** Issue #292: run a rule now. A dry run comes first; an event rule can run for one record. */
export const RunRuleDialog: React.FC<Props> = ({ rule, onClose, onRan, onToast }) => {
  const forRecord = rule.triggerType === 'Event';
  const [record, setRecord] = useState('');
  // The dry run that Run now would repeat for real; cleared when the record changes
  const [preview, setPreview] = useState<PreviewStep[] | null>(null);
  const [busy, setBusy] = useState(false);

  const url = (dryRun: boolean) => {
    const query = new URLSearchParams({ dryRun: String(dryRun) });
    if (forRecord && record.trim()) query.set('record', record.trim());
    return `/api/automation/rules/${rule.id}/run?${query}`;
  };

  const send = async (work: () => Promise<void>, failure: string) => {
    setBusy(true);
    try {
      await work();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : failure, 'error');
    } finally {
      setBusy(false);
    }
  };

  const dryRun = () => send(async () => {
    const res = await adminApi.post<{ steps: PreviewStep[] }>(url(true));
    setPreview(res.steps ?? []);
  }, 'Dry run failed.');

  const run = () => send(async () => {
    await adminApi.post(url(false));
    onToast(`Ran "${rule.name}"`);
    onRan();
  }, 'Run failed.');

  return (
    <div className="modal-backdrop">
      <div className="modal" role="dialog" aria-modal="true" aria-labelledby="run-rule-title">
        <div className="modal-header">
          <h2 id="run-rule-title">Run now: {rule.name}</h2>
          <button type="button" className="btn btn-sm" onClick={onClose} aria-label="Close"><X size={14} /></button>
        </div>
        {forRecord && (
          <div className="field">
            <label htmlFor="run-record">For one record (optional): case number or record ID</label>
            <input type="text" id="run-record" maxLength={100} value={record} onChange={(e) => { setRecord(e.target.value); setPreview(null); }} />
          </div>
        )}
        <p style={{ color: 'var(--muted)' }}>Do a dry run first to see what would happen. Nothing changes until you press Run now. Run now is not held to the rule's hourly limit.</p>
        {preview && (
          <div className="banner banner-info" role="status" style={{ display: 'block' }}>
            <strong>Dry run: nothing was changed.</strong>
            {!preview.length && <p>This rule would do nothing.</p>}
            {preview.map((step, i) => (
              <div key={i}>
                <p>{step.summary}</p>
                {step.items.length > 0 && <ul>{step.items.map((item, j) => <li key={j}>{item}</li>)}</ul>}
              </div>
            ))}
          </div>
        )}
        <div className="modal-footer">
          <button type="button" className="btn" onClick={onClose}>Cancel</button>
          <button type="button" className="btn" onClick={() => void dryRun()} disabled={busy}>Dry run</button>
          <button type="button" className="btn btn-primary" onClick={() => void run()} disabled={busy || !preview}>Run now</button>
        </div>
      </div>
    </div>
  );
};
