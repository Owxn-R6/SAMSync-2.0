import { useEffect, useState } from 'react';
import { apiJson } from '../../api/client';
import { useRole } from '../../auth/RoleContext';
import { formatTableDate } from '../../utils/tableControls';

interface OptOutStatus {
  optedOut: boolean;
  hasEmail: boolean;
  source?: string;
  channel?: string | null;
  note?: string | null;
  createdAt?: string;
  by?: string | null;
}

const CHANNELS = ['Phone', 'Email', 'In person', 'Other'];

/**
 * Issue #138: staff record that a contact asked to be taken off mailing lists (same store as the unsubscribe link, by
 * address). Only an Admin can remove a staff opt-out made by mistake. The API enforces both.
 */
export function MailingOptOut({ contactId, canWrite }: { contactId: string; canWrite: boolean }) {
  const { role } = useRole();
  const [status, setStatus] = useState<OptOutStatus | null>(null);
  const [form, setForm] = useState<'optOut' | 'remove' | null>(null);
  const [channel, setChannel] = useState('');
  const [text, setText] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let live = true;
    apiJson<OptOutStatus>(`/mailing-list/opt-out/${encodeURIComponent(contactId)}`, role)
      .then((s) => live && setStatus(s))
      .catch(() => live && setStatus(null));
    return () => {
      live = false;
    };
  }, [contactId, role]);

  const send = async (path: string, body: unknown) => {
    setBusy(true);
    setError('');
    try {
      setStatus(await apiJson<OptOutStatus>(path, role, { method: 'POST', body }));
      setForm(null);
      setText('');
      setChannel('');
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Unknown error');
    } finally {
      setBusy(false);
    }
  };

  if (!status) return null;
  const path = `/mailing-list/opt-out/${encodeURIComponent(contactId)}`;

  return (
    <div className="form-group" style={{ marginTop: 16 }}>
      <strong>Mailings</strong>
      {status.optedOut ? (
        <p>
          Opted out of mailings ({formatTableDate(status.createdAt)},{' '}
          {status.source === 'Staff' ? `by ${status.by ?? 'a former user'}${status.channel ? `, asked by ${status.channel.toLowerCase()}` : ''}` : 'via unsubscribe link'})
          {status.note ? `: ${status.note}` : ''}
        </p>
      ) : (
        <p>{status.hasEmail ? 'On mailing lists.' : 'No valid email address, so never on mailing lists.'}</p>
      )}

      {form === null && !status.optedOut && status.hasEmail && canWrite && (
        <button type="button" className="btn" onClick={() => setForm('optOut')}>Opt out of mailings</button>
      )}
      {form === null && status.optedOut && status.source === 'Staff' && role === 'Admin' && (
        <button type="button" className="btn" onClick={() => setForm('remove')}>Remove opt-out</button>
      )}

      {form === 'optOut' && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
          <label htmlFor="optout-channel">How did they ask? *</label>
          <select id="optout-channel" className="select" value={channel} onChange={(e) => setChannel(e.target.value)}>
            <option value="">Choose...</option>
            {CHANNELS.map((c) => <option key={c} value={c}>{c}</option>)}
          </select>
          <label htmlFor="optout-note">Note</label>
          <input id="optout-note" className="input" maxLength={500} value={text} onChange={(e) => setText(e.target.value)} />
          <p>Every contact with this email address drops out of every future mailing list.</p>
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="button" className="btn btn-primary" disabled={busy || !channel} onClick={() => void send(path, { channel, note: text })}>
              Record opt-out
            </button>
            <button type="button" className="btn" onClick={() => setForm(null)}>Cancel</button>
          </div>
        </div>
      )}

      {form === 'remove' && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
          <label htmlFor="optout-reason">Why remove it? *</label>
          <input id="optout-reason" className="input" maxLength={500} value={text} onChange={(e) => setText(e.target.value)} />
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="button" className="btn btn-primary" disabled={busy || !text.trim()} onClick={() => void send(`${path}/remove`, { reason: text })}>
              Remove opt-out
            </button>
            <button type="button" className="btn" onClick={() => setForm(null)}>Cancel</button>
          </div>
        </div>
      )}

      {error && <p role="alert">{error}</p>}
    </div>
  );
}
