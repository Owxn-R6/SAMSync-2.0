import React, { useState } from 'react';
import { adminApi, ApiError } from '../api/adminApi';
import { confirmDialog } from '../utils/confirmDialog';

interface Props {
  /** null until the rule has been saved with the API call trigger */
  ruleId: string | null;
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

export const InboundEndpoint: React.FC<Props> = ({ ruleId, onToast }) => {
  const [secret, setSecret] = useState<string | null>(null);
  if (!ruleId) return <p style={{ color: 'var(--muted)' }}>Save the rule, then open it again to get its web address and secret.</p>;

  const generate = async () => {
    if (!(await confirmDialog({ title: 'Make a new secret?', message: 'Any old secret for this rule stops working.', confirmLabel: 'Make secret' }))) return;
    try {
      setSecret((await adminApi.post<{ secret: string }>(`/api/automation/rules/${ruleId}/inbound-secret`)).secret);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Could not make a secret.', 'error');
    }
  };

  return (
    <div>
      <p>
        Send a <strong>POST</strong> with <span className="mono">Content-Type: application/json</span> and{' '}
        <span className="mono">Authorization: Bearer &lt;secret&gt;</span> (up to 256 KB) to:
      </p>
      <p className="mono" style={{ wordBreak: 'break-all' }}>{`${globalThis.location?.origin ?? ''}/hooks/automation/${ruleId}`}</p>
      <button type="button" className="btn btn-sm" onClick={() => void generate()}>Generate new secret</button>
      {secret && (
        <div className="banner banner-info" role="status" style={{ display: 'block', marginTop: 8 }}>
          <strong>Copy this now: it is not shown again.</strong>
          <p className="mono" style={{ wordBreak: 'break-all' }}>{secret}</p>
        </div>
      )}
    </div>
  );
};
