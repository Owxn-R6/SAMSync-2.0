import { HelpTip } from '../../components/HelpTip';
import { useEffect, useState } from 'react';
import { apiJson } from '../../api/client';
import { useRole } from '../../auth/RoleContext';

/** Saves JSON the API returned as a file. */
function download(data: unknown, name: string) {
  const url = URL.createObjectURL(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  a.click();
  URL.revokeObjectURL(url);
}

/** A button that asks for a reason (and says what will happen) before it runs. */
function ReasonAction({ label, warning, confirm, run }: { label: string; warning: string; confirm: string; run: (reason: string) => Promise<void> }) {
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const id = `reason-${label.replace(/\W+/g, '-').toLowerCase()}`;

  if (!open) return <button type="button" className="btn" onClick={() => setOpen(true)}>{label}</button>;
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8, width: '100%' }}>
      <p>{warning}</p>
      <label htmlFor={id}>Reason *</label>
      <input id={id} className="input" maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      <div style={{ display: 'flex', gap: 8 }}>
        <button
          type="button"
          className="btn btn-primary"
          disabled={busy || !reason.trim()}
          onClick={async () => {
            setBusy(true);
            setError('');
            try {
              await run(reason.trim());
              setOpen(false);
              setReason('');
            } catch (e) {
              setError(e instanceof Error ? e.message : 'Unknown error');
            } finally {
              setBusy(false);
            }
          }}
        >
          {confirm}
        </button>
        <button type="button" className="btn" onClick={() => setOpen(false)}>Cancel</button>
      </div>
      {error && <p role="alert">{error}</p>}
    </div>
  );
}

/** Issue #580: an Admin exports what Sync holds about a contact, or removes their personal details for good. The API checks the role. */
export function ContactPersonalData({ contactId, onAnonymised }: { contactId: string; onAnonymised?: () => void }) {
  const { role } = useRole();
  const [done, setDone] = useState('');
  if (role !== 'Admin') return null;
  const base = `/personal-data/contacts/${encodeURIComponent(contactId)}`;
  return (
    <div className="form-group" style={{ marginTop: 16 }}>
      <strong>Personal data</strong>
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginTop: 4 }}>
        <ReasonAction
          label="Export data"
          warning="Downloads everything Sync holds about this contact as a JSON file. The export is audited."
          confirm="Download"
          run={async (reason) => download(await apiJson(`${base}/export`, role, { method: 'POST', body: { reason } }), `contact-${contactId}.json`)}
        />
        <ReasonAction
          label="Anonymise now"
          warning='Removes their name, email, job title and portal user name for good (the contact becomes "Removed contact"), drops the comments and links on their survey answers and their name from attendee lists. Scores, dates and the customer stay. An opt-out keeps blocking their address. This cannot be undone.'
          confirm="Anonymise"
          run={async (reason) => {
            await apiJson(`${base}/anonymise`, role, { method: 'POST', body: { reason } });
            setDone('Anonymised.');
            onAnonymised?.();
          }}
        />
      </div>
      {done && <p role="status">{done}</p>}
    </div>
  );
}

/** Issue #580: the account's legal hold, and "the customer left and wants their data deleted". Admins only; the API checks the role. */
export function AccountPersonalData({ accountId }: { accountId: string }) {
  const { role } = useRole();
  const [hold, setHold] = useState<boolean | null>(null);
  const [done, setDone] = useState('');
  const base = `/personal-data/accounts/${encodeURIComponent(accountId)}`;

  useEffect(() => {
    let live = true;
    if (role === 'Admin')
      apiJson<{ legalHold: boolean }>(base, role)
        .then((s) => live && setHold(s.legalHold))
        .catch(() => live && setHold(null));
    return () => {
      live = false;
    };
  }, [base, role]);

  if (role !== 'Admin' || hold === null) return null;
  return (
    <div className="card" style={{ marginBottom: 12 }}>
      <div className="label-row"><h3 className="card-title">Personal data</h3><HelpTip field="dataPrivacy" /></div>
      <p>
        {hold
          ? 'Under legal hold: the retention schedule and the anonymise actions leave this customer alone.'
          : 'Not under legal hold. The retention schedule applies.'}
      </p>
      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
        <ReasonAction
          label={hold ? 'Take off legal hold' : 'Put on legal hold'}
          warning={hold ? 'Retention and the anonymise actions will apply to this customer again.' : 'Pauses retention and blocks the anonymise actions for this customer until the hold is taken off.'}
          confirm={hold ? 'Take off hold' : 'Put on hold'}
          run={async (reason) => setHold((await apiJson<{ legalHold: boolean }>(`${base}/legal-hold`, role, { method: 'PUT', body: { onHold: !hold, reason } })).legalHold)}
        />
        {!hold && (
          <ReasonAction
            label="Anonymise all people data"
            warning="For a customer that has left and asked for their data to be deleted. Every contact becomes &quot;Removed contact&quot;; survey comments, activity attendees and notes, meeting attendees and notes, and case descriptions and comments are removed. The customer, dates, scores, counts, hours and values stay for reports. This cannot be undone."
            confirm="Anonymise everyone"
            run={async (reason) => {
              const r = await apiJson<{ counts: Record<string, number> }>(`${base}/anonymise`, role, { method: 'POST', body: { reason } });
              setDone(`Done: ${Object.entries(r.counts).map(([k, v]) => `${v} ${k}`).join(', ')}.`);
            }}
          />
        )}
      </div>
      {done && <p role="status">{done}</p>}
    </div>
  );
}
