import React, { useCallback, useEffect, useState } from 'react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { localDate } from '../utils/localDate';
import { Combobox } from './Combobox';

// What the customer agreed to, and who agreed it (GET and POST /api/consultancy/{id}/sow). Lines are only ever added: the API and
// the database have no way to change or delete one, so a mistake is taken back with a reason and both lines stay.
// KEEP IN STEP: the kinds and types are also in SamSowLine (SowEntities.cs), db/141 and ORBIT's sow.js

type Kind = 'Signed' | 'Agreed' | 'Added' | 'Left out' | 'Not included' | 'Signed off' | 'Taken back';
type ItemType = '' | 'Devices' | 'Extenders' | 'Connector' | 'Other';

export interface SowLine {
  id: string;
  kind: Kind;
  itemType: ItemType;
  item: string;
  quantity: number | null;
  reason: string;
  happenedOn: string;
  takesBackId: string | null;
  recordedAt: string;
  agreedBy: string;
  recordedBy: string;
  takenBack: boolean;
}

export interface SowDetail {
  projectId: string;
  contacts: { id: string; fullName: string }[];
  lines: SowLine[];
}

type NewLine = Partial<Pick<SowLine, 'itemType' | 'item' | 'quantity' | 'reason'>> & { kind: Kind; happenedOn: string; agreedByContactId?: string | null; takesBackId?: string };
type Step = 'new' | 'Added' | 'Left out' | 'Not included' | 'Signed off' | null;

const day = (iso: string) => new Date(`${iso.slice(0, 10)}T00:00:00Z`).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });
const each = (text: string) => text.split('\n').map((x) => x.trim()).filter((x, i, all) => x && all.findIndex((y) => y.toLowerCase() === x.toLowerCase()) === i);
const nameOf = (l: SowLine) => {
  const n = l.quantity?.toLocaleString('en-GB');
  if (l.itemType === 'Devices') return n ? `${n} device${l.quantity === 1 ? '' : 's'}` : 'Devices';
  if (l.itemType === 'Extenders') return n ? `${n} Extender${l.quantity === 1 ? '' : 's'}` : 'Extenders';
  return l.item;
};
const badge: Record<Kind, string> = { Signed: 'badge-green', 'Signed off': 'badge-green', Agreed: 'badge-blue', Added: 'badge-blue', 'Left out': 'badge-amber', 'Not included': '', 'Taken back': 'badge-red' };
const blank = { on: '', who: '', devices: '', extenders: '', connectors: '', others: '', not: '', type: 'Connector' as ItemType, item: '', quantity: '', reason: '' };

export const SowCard: React.FC<{ projectId: string }> = ({ projectId }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const canWrite = can('consultancy:write');
  const [detail, setDetail] = useState<SowDetail | null>(null);
  const [failed, setFailed] = useState(false);
  const [step, setStep] = useState<Step>(null);
  const [form, setForm] = useState(blank);
  const [back, setBack] = useState<{ id: string; reason: string } | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const url = `/consultancy/${encodeURIComponent(projectId)}/sow`;

  const load = useCallback(
    () =>
      apiJson<SowDetail>(url, role)
        .then((d) => {
          const good = Array.isArray(d?.lines) && Array.isArray(d.contacts);
          setDetail(good ? d : null);
          setFailed(!good);
        })
        .catch(() => setFailed(true)),
    [url, role]
  );
  const reconnects = useReconnectCount();
  useEffect(() => {
    void load();
  }, [load, reconnects]);

  const add = async (lines: NewLine[], done: string) => {
    if (busy) return;
    setBusy(true);
    try {
      setDetail(await apiJson<SowDetail>(url, role, { method: 'POST', body: { lines } }));
      setStep(null);
      setBack(null);
      setError('');
      showToast(done);
    } catch (err) {
      setError(err instanceof Error ? err.message : "It wasn't saved.");
    } finally {
      setBusy(false);
    }
  };

  if (!detail) return failed ? <div className="alert-info">The SOW couldn&apos;t be loaded. Try again in a moment.</div> : <p style={{ color: 'var(--muted)' }}>Loading…</p>;

  const live = detail.lines.filter((l) => !l.takenBack && l.kind !== 'Taken back');
  const signed = live.find((l) => l.kind === 'Signed');
  const off = live.find((l) => l.kind === 'Signed off');
  const leftOut = live.filter((l) => l.kind === 'Left out');
  const same = (a: SowLine, b: SowLine) => a.itemType === b.itemType && a.item.toLowerCase() === b.item.toLowerCase();
  const inSow = live.filter((l) => l.kind === 'Agreed' || l.kind === 'Added');
  const canLeave = inSow.filter((l, i) => !leftOut.some((o) => same(o, l)) && inSow.findIndex((x) => same(x, l)) === i);
  const patch = (p: Partial<typeof blank>) => setForm((f) => ({ ...f, ...p }));
  const open = (s: Step) => {
    setForm({ ...blank, on: localDate(), who: detail.contacts.length === 1 ? detail.contacts[0].id : '', item: s === 'Left out' ? canLeave[0]?.id ?? '' : '' });
    setBack(null);
    setError('');
    setStep(s);
  };

  const save = (e: React.FormEvent) => {
    e.preventDefault();
    const base = { happenedOn: form.on, agreedByContactId: form.who || null };
    if (step === 'new') {
      const lines: NewLine[] = [{ ...base, kind: 'Signed' }];
      if (form.devices) lines.push({ ...base, kind: 'Agreed', itemType: 'Devices', quantity: Number(form.devices) });
      if (form.extenders) lines.push({ ...base, kind: 'Agreed', itemType: 'Extenders', quantity: Number(form.extenders) });
      each(form.connectors).forEach((item) => lines.push({ ...base, kind: 'Agreed', itemType: 'Connector', item }));
      each(form.others).forEach((item) => lines.push({ ...base, kind: 'Agreed', itemType: 'Other', item }));
      if (lines.length === 1) return setError('Add at least one thing they agreed to.');
      each(form.not).forEach((item) => lines.push({ ...base, kind: 'Not included', itemType: 'Other', item }));
      return void add(lines, 'SOW saved');
    }
    if (step === 'Signed off') return void add([{ ...base, kind: step }], 'Work signed off');
    if (step === 'Not included') return void add([{ ...base, kind: step, itemType: 'Other', item: form.item }], 'Added to the SOW');
    if (step === 'Left out') {
      const was = inSow.find((l) => l.id === form.item);
      return was && void add([{ ...base, kind: step, itemType: was.itemType, item: was.item, reason: form.reason }], 'Added to the history');
    }
    if (step === 'Added') void add([{ ...base, kind: step, itemType: form.type, item: form.item, quantity: form.quantity ? Number(form.quantity) : null, reason: form.reason }], 'Added to the SOW');
  };

  const counted = form.type === 'Devices' || form.type === 'Extenders';
  const text = (id: string, label: string, key: 'connectors' | 'others' | 'not', placeholder: string) => (
    <div className="form-group full">
      <label htmlFor={id}>{label}</label>
      <textarea id={id} className="textarea" rows={3} placeholder={placeholder} value={form[key]} onChange={(e) => patch({ [key]: e.target.value })} />
    </div>
  );
  const number = (id: string, label: string, key: 'devices' | 'extenders' | 'quantity', required = false) => (
    <div className="form-group">
      <label htmlFor={id}>{label}</label>
      <input id={id} className="input" type="number" min={1} max={10000000} step={1} required={required} value={form[key]} onChange={(e) => patch({ [key]: e.target.value })} />
    </div>
  );
  const titles: Record<Exclude<Step, null>, string> = { new: 'What they agreed to', Added: 'Something they agreed to later', 'Left out': 'Something that was left out', 'Not included': "Something that isn't included", 'Signed off': 'They signed off the work' };

  return (
    <>
      <div className="card">
        <div className="card-header">
          <h3>What they agreed to</h3>
          {canWrite && !step && signed && (
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              <button type="button" className="btn" onClick={() => open('Added')}>Agreed later</button>
              {canLeave.length > 0 && <button type="button" className="btn" onClick={() => open('Left out')}>Left out</button>}
              <button type="button" className="btn" onClick={() => open('Not included')}>Not included</button>
              {!off && <button type="button" className="btn btn-primary" onClick={() => open('Signed off')}>Work signed off</button>}
            </div>
          )}
        </div>
        <div className="card-body">
          {error && <div className="alert-error" role="alert" style={{ marginBottom: 12 }}>{error}</div>}
          {!signed && !step && (
            <>
              <p style={{ marginTop: 0 }}>Nothing has been added yet. Add what the customer signed for, and ORBIT checks it against what&apos;s really there.</p>
              {canWrite && <button type="button" className="btn btn-primary" onClick={() => open('new')}>Add what they agreed to</button>}
            </>
          )}
          {step && detail.contacts.length === 0 && <div className="alert-info" style={{ marginBottom: 12 }}>This customer has no contacts yet. Add whoever agreed it to the customer first.</div>}
          {step && (
            <form onSubmit={save} aria-label={titles[step]} style={{ marginBottom: signed ? 18 : 0 }}>
              <h4 style={{ margin: '0 0 10px' }}>{titles[step]}</h4>
              <div className="form-grid">
                {step === 'new' && (
                  <>
                    {number('sow-devices', 'Devices', 'devices')}
                    {number('sow-extenders', 'Extenders', 'extenders')}
                    {text('sow-connectors', 'Connectors, one on each line', 'connectors', 'Microsoft 365')}
                    {text('sow-others', 'Anything else, one on each line', 'others', 'Two days of training')}
                    {text('sow-not', 'Not included, one on each line', 'not', 'Upgrading agents after sign-off')}
                  </>
                )}
                {step === 'Added' && (
                  <>
                    <div className="form-group">
                      <label htmlFor="sow-type">What</label>
                      <Combobox id="sow-type" className="select" value={form.type} onChange={(e) => patch({ type: e.target.value as ItemType, item: '', quantity: '' })}>
                        <option value="Connector">Connector</option>
                        <option value="Devices">More devices</option>
                        <option value="Extenders">More Extenders</option>
                        <option value="Other">Something else</option>
                      </Combobox>
                    </div>
                    {counted ? number('sow-quantity', 'How many more', 'quantity', true) : null}
                  </>
                )}
                {((step === 'Added' && !counted) || step === 'Not included') && (
                  <div className="form-group">
                    <label htmlFor="sow-item">Name</label>
                    <input id="sow-item" className="input" required maxLength={200} value={form.item} onChange={(e) => patch({ item: e.target.value })} />
                  </div>
                )}
                {step === 'Left out' && (
                  <div className="form-group">
                    <label htmlFor="sow-left">What</label>
                    <Combobox id="sow-left" className="select" value={form.item} onChange={(e) => patch({ item: e.target.value })}>
                      {canLeave.map((l) => (
                        <option key={l.id} value={l.id}>{l.item || (l.itemType === 'Devices' ? 'Some of the devices' : 'Some of the Extenders')}</option>
                      ))}
                    </Combobox>
                  </div>
                )}
                {(step === 'Left out' || step === 'Added') && (
                  <div className="form-group full">
                    <label htmlFor="sow-reason">Why{step === 'Added' ? ' (if there was a reason)' : ''}</label>
                    <input id="sow-reason" className="input" required={step === 'Left out'} maxLength={500} placeholder="In plain words. The customer may read this, so no names" value={form.reason} onChange={(e) => patch({ reason: e.target.value })} />
                  </div>
                )}
                <div className="form-group">
                  <label htmlFor="sow-who">{step === 'new' ? 'Signed by' : 'Agreed by'}</label>
                  <Combobox id="sow-who" className="select" value={form.who} onChange={(e) => patch({ who: e.target.value })}>
                    <option value="">Pick a contact</option>
                    {detail.contacts.map((c) => (
                      <option key={c.id} value={c.id}>{c.fullName}</option>
                    ))}
                  </Combobox>
                </div>
                <div className="form-group">
                  <label htmlFor="sow-on">On</label>
                  <input id="sow-on" className="input" type="date" required max={localDate()} min={step === 'new' ? undefined : signed?.happenedOn} value={form.on} onChange={(e) => patch({ on: e.target.value })} />
                </div>
              </div>
              <p style={{ fontSize: 13, color: 'var(--muted)', margin: '4px 0 12px' }}>Once saved it can&apos;t be changed or deleted, by anybody. A mistake can be taken back, and both stay in the history.</p>
              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
                <button type="button" className="btn" onClick={() => { setStep(null); setError(''); }}>Cancel</button>
                <button type="submit" className="btn btn-primary" disabled={busy || (!form.who && step !== 'Not included')}>{busy ? 'Saving...' : 'Save'}</button>
              </div>
            </form>
          )}
          {signed && (
            <table className="data-table">
              <thead><tr><th scope="col">What</th><th scope="col">Type</th><th scope="col">How it stands</th></tr></thead>
              <tbody>
                {[...inSow, ...live.filter((l) => l.kind === 'Not included')].map((l) => {
                  const left = l.kind === 'Not included' ? undefined : leftOut.find((o) => same(o, l));
                  return (
                    <tr key={l.id}>
                      <td style={{ fontWeight: 600 }}>{nameOf(l)}</td>
                      <td>{l.item ? (l.itemType === 'Connector' ? 'Connector' : 'Other') : l.itemType}</td>
                      <td>
                        {l.kind === 'Not included' ? 'Not included' : left ? `${l.item ? 'Left out' : 'Some left out'}: ${left.reason}` : l.kind === 'Added' ? `Agreed later, ${day(l.happenedOn)}` : 'Agreed'}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </div>
      </div>

      {detail.lines.length > 0 && (
        <div className="card">
          <div className="card-header"><h3>Who agreed it, and when</h3></div>
          <div className="card-body">
            <table className="data-table">
              <thead><tr><th scope="col">Date</th><th scope="col">What happened</th><th scope="col">Agreed by</th><th scope="col">Typed in by</th>{canWrite && <th scope="col"><span className="sr-only">Take back</span></th>}</tr></thead>
              <tbody>
                {detail.lines.map((l) => {
                  const was = l.takesBackId ? detail.lines.find((x) => x.id === l.takesBackId) : undefined;
                  return (
                    <tr key={l.id} style={l.takenBack ? { opacity: 0.65 } : undefined}>
                      <td style={{ whiteSpace: 'nowrap' }}>{day(l.happenedOn)}</td>
                      <td>
                        <span className={`badge ${badge[l.kind]}`}>{l.kind}</span>{' '}
                        <span style={l.takenBack ? { textDecoration: 'line-through' } : undefined}>{was ? `${was.kind}${nameOf(was) ? `: ${nameOf(was)}` : ''}` : nameOf(l)}</span>
                        {l.takenBack && ' (taken back)'}
                        {l.reason && <div style={{ color: 'var(--muted)', fontSize: 13 }}>{l.reason}</div>}
                        {back?.id === l.id && (
                          <form style={{ display: 'flex', gap: 8, marginTop: 8 }} onSubmit={(e) => { e.preventDefault(); void add([{ kind: 'Taken back', takesBackId: l.id, reason: back.reason, happenedOn: localDate() }], 'Taken back'); }}>
                            <input className="input" aria-label="Why it's being taken back" placeholder="Why?" required maxLength={500} value={back.reason} onChange={(e) => setBack({ id: l.id, reason: e.target.value })} />
                            <button type="submit" className="btn btn-primary" disabled={busy}>Take back</button>
                            <button type="button" className="btn" onClick={() => setBack(null)}>Cancel</button>
                          </form>
                        )}
                      </td>
                      <td>{l.agreedBy || '—'}</td>
                      <td>{l.recordedBy || '—'}<div style={{ color: 'var(--muted)', fontSize: 13 }}>{new Date(l.recordedAt).toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' })}</div></td>
                      {canWrite && (
                        <td style={{ textAlign: 'right' }}>
                          {!l.takenBack && l.kind !== 'Taken back' && !(l.kind === 'Signed' && live.length > 1) && back?.id !== l.id && (
                            <button type="button" className="btn" aria-label={`Take back ${l.kind}${nameOf(l) ? ` ${nameOf(l)}` : ''}`} onClick={() => { setStep(null); setError(''); setBack({ id: l.id, reason: '' }); }}>Take back</button>
                          )}
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </>
  );
};
