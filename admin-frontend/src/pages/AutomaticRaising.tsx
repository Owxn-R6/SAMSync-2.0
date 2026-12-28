import { useEffect, useState } from 'react';
import { CircleStop, Play } from 'lucide-react';
import { Link } from 'react-router-dom';
import { adminApi, ApiError } from '../api/adminApi';
import { useUnsavedWarning } from '../hooks/useUnsavedWarning';
import { AccountOption, PlatformConnection } from '../types';
import { AutoRaise, AutoRaiseChoices, choicesOf, KINDS, summaryOf } from './autoRaise';
import { confirmDialog } from '../utils/confirmDialog';

// With this many customers or more, the list gets a search box
const SEARCH_FROM = 9;

interface Props {
  connection: PlatformConnection;
  accounts: AccountOption[];
  // Only needed when there is more than one ServiceNow connection to tell apart
  showName: boolean;
}

/** Issue #21: lets ORBIT raise cases by itself, off until an admin switches it on. They only go on the "not sent" list. */
export function AutomaticRaising({ connection, accounts, showName }: Props) {
  const url = `/api/connections/${connection.id}/auto-raise`;
  // null until loaded, so a failed load can never be saved over the real choices
  const [saved, setSaved] = useState<AutoRaise | null>(null);
  const [draft, setDraft] = useState<AutoRaiseChoices | null>(null);
  const [search, setSearch] = useState('');
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let gone = false;
    adminApi.get<AutoRaise>(url).then(
      (r) => {
        if (gone) return;
        setSaved(r);
        setDraft(r);
      },
      (err) => {
        if (!gone) setError(err instanceof ApiError ? err.message : 'Automatic raising settings did not load.');
      }
    );
    return () => {
      gone = true;
    };
  }, [url]);

  const changed = !!saved && !!draft && JSON.stringify(choicesOf(saved, accounts)) !== JSON.stringify(choicesOf(draft, accounts));
  useUnsavedWarning(changed);

  if (!saved || !draft) {
    return (
      <div className="card auto-raise">
        <h2 className="card-title">Automatic raising</h2>
        <p role={error ? 'alert' : undefined} style={{ margin: '8px 0 0', color: error ? 'var(--red-fg)' : 'var(--muted)' }}>
          {error || 'Loading…'}
        </p>
      </div>
    );
  }

  const change = (patch: Partial<AutoRaiseChoices>) => {
    setDraft({ ...draft, ...patch });
    setMessage('');
    setError('');
  };
  const run = async (call: () => Promise<AutoRaise>, said: string, keepDraft = false) => {
    setBusy(true);
    setMessage('');
    setError('');
    try {
      const next = await call();
      setSaved(next);
      if (!keepDraft) setDraft(next);
      setMessage(said);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Something went wrong.');
    } finally {
      setBusy(false);
    }
  };

  const summary = summaryOf(draft, accounts);
  const save = async () => {
    if (
      saved.isOn &&
      !(await confirmDialog({
        title: 'Save these choices?',
        message: `Automatic raising is on, so this applies straight away.\n\n${summary}\n\nIf it now covers more customers, colours or kinds of problem, it starts again from now: older problems aren't raised.`,
        confirmLabel: 'Save',
      }))
    )
      return;
    void run(() => adminApi.put<AutoRaise>(url, choicesOf(draft, accounts)), 'Saved.');
  };
  const turnOn = async () => {
    if (
      !(await confirmDialog({
        title: 'Turn on automatic raising?',
        message: `${summary}\n\nOnly problems found from now on are raised. Sending to ServiceNow is switched off, so they only go on the "not sent" list.`,
        confirmLabel: 'Turn on',
      }))
    )
      return;
    void run(() => adminApi.post<AutoRaise>(`${url}/on`), 'Automatic raising is on.');
  };
  // Never asks and never waits for unsaved choices: stopping has to be easy
  const stop = () => void run(() => adminApi.post<AutoRaise>(`${url}/off`), 'Automatic raising is stopped.', true);

  const whyNotOn = !connection.isEnabled ? 'This connection is switched off. Switch it on first.' : changed ? 'Save your choices first.' : '';
  const chosen = choicesOf(draft, accounts).accountIds.length;
  const words = search.trim().toLowerCase();
  const offered = words ? accounts.filter((a) => a.name.toLowerCase().includes(words)) : accounts;
  const toggled = (all: string[], key: string) => (all.includes(key) ? all.filter((k) => k !== key) : [...all, key]);
  const numbers = [
    { key: 'readingsBeforeRaising', label: 'Readings in a row before raising', most: saved.most.readings, hint: 'More than 1 ignores a problem that clears by itself.' },
    { key: 'maxPerCustomerPerDay', label: 'Most for one customer in a day', most: saved.most.perCustomer, hint: '' },
    { key: 'maxPerDay', label: 'Most in a day, all customers together', most: saved.most.perDay, hint: '' },
  ] as const;

  return (
    <section className="card auto-raise" aria-label={`Automatic raising${showName ? `, ${connection.displayName}` : ''}`}>
      <div className="card-header">
        <div>
          <h2 className="card-title">
            Automatic raising{showName && ` · ${connection.displayName}`}{' '}
            <span className={`pill ${saved.isOn ? 'pill-green' : 'pill-muted'}`}>{saved.isOn ? 'On' : 'Off'}</span>
          </h2>
          <div className="conn-sub">
            {saved.isOn
              ? `Since ${new Date(saved.switchedOnAt ?? '').toLocaleString()}${saved.switchedOnBy ? `, switched on by ${saved.switchedOnBy}` : ''}. Only problems found since then are raised.`
              : 'A person checks and raises every case. Turn this on and ORBIT raises new problems by itself.'}
          </div>
        </div>
        {saved.isOn ? (
          <button type="button" className="btn btn-danger" disabled={busy} onClick={stop}>
            <CircleStop size={14} />
            <span>Stop automatic raising</span>
          </button>
        ) : (
          <div className="auto-raise-on">
            {whyNotOn && <small className="field-hint">{whyNotOn}</small>}
            <button type="button" className="btn" disabled={busy || !!whyNotOn} onClick={() => void turnOn()}>
              <Play size={14} />
              <span>Turn on…</span>
            </button>
          </div>
        )}
      </div>

      <div className="banner banner-warn">
        Sending to ServiceNow is switched off, so nothing raised here reaches ServiceNow. It goes on the{' '}
        <Link to="/connections?tab=operations">&ldquo;not sent&rdquo; list</Link> for someone to check.
      </div>

      <p className="auto-raise-summary">
        <strong>{changed ? 'If you save this' : saved.isOn ? 'Now' : 'When on'}:</strong> {summary}
      </p>

      <div className="auto-raise-groups">
        <fieldset>
          <legend>Which customers</legend>
          <label className="check-line">
            <input type="radio" name={`customers-${connection.id}`} checked={draft.allCustomers} onChange={() => change({ allCustomers: true })} />
            <span>All customers</span>
          </label>
          <label className="check-line">
            <input type="radio" name={`customers-${connection.id}`} checked={!draft.allCustomers} onChange={() => change({ allCustomers: false })} />
            <span>Only the ones I choose{!draft.allCustomers && ` (${chosen} chosen)`}</span>
          </label>
          {!draft.allCustomers && (
            <>
              {accounts.length >= SEARCH_FROM && (
                <input
                  type="search"
                  className="conn-search"
                  aria-label="Search customers"
                  placeholder="Search customers"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              )}
              <div className="field-picker-grid">
                {offered.map((a) => (
                  <label key={a.id} className="field-picker-item">
                    <input type="checkbox" checked={draft.accountIds.includes(a.id)} onChange={() => change({ accountIds: toggled(draft.accountIds, a.id) })} />
                    <span>{a.name}</span>
                  </label>
                ))}
                {offered.length === 0 && <small className="field-hint">No customer to show.</small>}
              </div>
            </>
          )}
        </fieldset>

        <fieldset>
          <legend>Which problems</legend>
          <label className="check-line">
            <input type="radio" name={`levels-${connection.id}`} checked={!draft.includeAmber} onChange={() => change({ includeAmber: false })} />
            <span>Red only</span>
          </label>
          <label className="check-line">
            <input type="radio" name={`levels-${connection.id}`} checked={draft.includeAmber} onChange={() => change({ includeAmber: true })} />
            <span>Red and amber</span>
          </label>
          <hr />
          {KINDS.map((k) => (
            <label key={k.key} className="check-line">
              <input type="checkbox" checked={draft.kinds.includes(k.key)} onChange={() => change({ kinds: toggled(draft.kinds, k.key) })} />
              <span>{k.label}</span>
            </label>
          ))}
        </fieldset>

        <fieldset>
          <legend>Limits</legend>
          {numbers.map((n) => (
            <div key={n.key} className="field">
              <label htmlFor={`${n.key}-${connection.id}`}>{n.label}</label>
              <input
                id={`${n.key}-${connection.id}`}
                type="number"
                min={1}
                max={n.most}
                value={draft[n.key] || ''}
                onChange={(e) => change({ [n.key]: Math.trunc(Number(e.target.value)) || 0 })}
              />
              <small className="field-hint">
                1 to {n.most}. {n.hint}
              </small>
            </div>
          ))}
        </fieldset>
      </div>

      <div className="auto-raise-foot">
        <button type="button" className="btn btn-primary" disabled={!changed || busy} onClick={() => void save()}>
          Save choices
        </button>
        {changed && (
          <button type="button" className="btn" disabled={busy} onClick={() => change(saved)}>
            Undo changes
          </button>
        )}
        {message && <span role="status">{message}</span>}
        {error && (
          <span role="alert" style={{ color: 'var(--red-fg)' }}>
            {error}
          </span>
        )}
      </div>
    </section>
  );
}
