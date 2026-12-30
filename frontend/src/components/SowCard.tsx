import React, { useCallback, useEffect, useRef, useState } from 'react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';
import { formatDate, formatDateTime, localDate } from '../utils/localDate';
import { Combobox } from './Combobox';
import { confirmDialog } from './confirmDialog';
import { daysText } from './sowHours';

// What the customer agreed to, and who agreed it (GET and POST /api/consultancy/{id}/sow). Lines are only ever added: the API and
// the database have no way to change or delete one, so a mistake is taken back with a reason and both lines stay.
// KEEP IN STEP: the kinds and types are also in SamSowLine (SowEntities.cs), db/141 and ORBIT's sow.js

type Kind = 'Signed' | 'Agreed' | 'Added' | 'Left out' | 'Not included' | 'Signed off' | 'Taken back';
type ItemType = '' | 'Platform' | 'SSO' | 'Devices' | 'Extenders' | 'Connector' | 'Other';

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
  version?: number;
  /** Planned hours for the item; for Extenders, for each one */
  hours?: number | null;
}

export interface SowDetail {
  projectId: string;
  contacts: { id: string; fullName: string }[];
  lines: SowLine[];
  version?: number;
  state?: 'None' | 'Created' | 'Signed';
  required?: boolean;
  locked?: boolean;
  override?: { reason: string; by: string; at: string } | null;
  suggested?: { platforms: string[]; sso: string; connectors: string[] } | null;
  totalHours?: number;
  defaultHours?: Partial<Record<ItemType, number>>;
}

type NewLine = Partial<Pick<SowLine, 'itemType' | 'item' | 'quantity' | 'reason' | 'hours'>> & { kind: Kind; happenedOn: string; agreedByContactId?: string | null; takesBackId?: string };
type Step = 'new' | 'Signed' | 'Agreed' | 'Added' | 'Left out' | 'Not included' | 'Signed off' | null;

const day = (iso: string) => formatDate(iso.slice(0, 10));
const each = (text: string) => text.split('\n').map((x) => x.trim()).filter((x, i, all) => x && all.findIndex((y) => y.toLowerCase() === x.toLowerCase()) === i);
const nameOf = (l: SowLine) => {
  const n = l.quantity?.toLocaleString('en-GB');
  if (l.itemType === 'Devices') return n ? `${n} device${l.quantity === 1 ? '' : 's'}` : 'Devices';
  if (l.itemType === 'Extenders') return n ? `${n} Extender${l.quantity === 1 ? '' : 's'}` : 'Extenders';
  return l.item;
};
const badge: Record<Kind, string> = { Signed: 'badge-green', 'Signed off': 'badge-green', Agreed: 'badge-blue', Added: 'badge-blue', 'Left out': 'badge-amber', 'Not included': '', 'Taken back': 'badge-red' };
const typeName: Partial<Record<ItemType, string>> = { SSO: 'Single sign-on', '': 'Other' };
const blank = { on: '', who: '', platforms: '', sso: '', devices: '', extenders: '', connectors: '', others: '', not: '', type: 'Connector' as ItemType, item: '', quantity: '', reason: '', hours: {} as Record<string, string> };
const hoursKey = (type: ItemType, item: string) => `${type}:${item.toLowerCase()}`;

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
  const [why, setWhy] = useState<string | null>(null); // the "go ahead without this" form, when open
  const [prefilled, setPrefilled] = useState(false);
  const heading = useRef<HTMLHeadingElement>(null);
  const { refreshWork } = useSamSyncData();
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

  const send = async (path: string, body: object, done: string) => {
    if (busy) return;
    setBusy(true);
    try {
      setDetail(await apiJson<SowDetail>(url + path, role, { method: 'POST', body }));
      setStep(null);
      setBack(null);
      setWhy(null);
      setError('');
      showToast(done);
      // The server creates and changes tasks as the SOW changes
      refreshWork();
      heading.current?.focus();
    } catch (err) {
      setError(err instanceof Error ? err.message : "It wasn't saved.");
      // It may have changed under us, such as becoming locked
      void load();
    } finally {
      setBusy(false);
    }
  };
  const add = (lines: NewLine[], done: string) => send('', { lines }, done);

  if (!detail) return failed ? <div className="alert-info">The SOW couldn&apos;t be loaded. Try again in a moment.</div> : <p style={{ color: 'var(--muted)' }}>Loading…</p>;

  const required = !!detail.required;
  const locked = !!detail.locked;
  const version = detail.version ?? 1;
  const current = (l: SowLine) => (l.version ?? 1) === version;
  const manyVersions = detail.lines.some((l) => (l.version ?? 1) > 1);
  const live = detail.lines.filter((l) => current(l) && !l.takenBack && l.kind !== 'Taken back');
  const signed = live.find((l) => l.kind === 'Signed');
  const off = live.find((l) => l.kind === 'Signed off');
  const leftOut = live.filter((l) => l.kind === 'Left out');
  const same = (a: SowLine, b: SowLine) => a.itemType === b.itemType && a.item.toLowerCase() === b.item.toLowerCase();
  const inSow = live.filter((l) => l.kind === 'Agreed' || l.kind === 'Added');
  const rows = [...inSow, ...live.filter((l) => l.kind === 'Not included')];
  const created = inSow.length > 0;
  const canLeave = inSow.filter((l, i) => !leftOut.some((o) => same(o, l)) && inSow.findIndex((x) => same(x, l)) === i);
  const patch = (p: Partial<typeof blank>) => setForm((f) => ({ ...f, ...p }));
  // Only a SOW that makes the tasks has hours to plan, and only on a server that keeps them
  const defaults = required ? detail.defaultHours : undefined;
  const hoursText = (key: string, type: ItemType) => form.hours[key] ?? String(defaults?.[type] ?? '');
  const hoursOf = (key: string, type: ItemType) => {
    const text = hoursText(key, type);
    return defaults?.[type] === undefined ? {} : { hours: text === '' ? null : Number(text) };
  };
  const hoursBox = (key: string, type: ItemType, label: string) => {
    if (defaults?.[type] === undefined) return null;
    const id = `sow-hours-${key.replace(/\W+/g, '-')}`;
    return (
      <div className="form-group" key={key}>
        <label htmlFor={id}>{label}</label>
        <input id={id} className="input" type="number" min={0} max={1000} step="any" value={hoursText(key, type)}
          onChange={(e) => { const value = e.target.value; setForm((f) => ({ ...f, hours: { ...f.hours, [key]: value } })); }} />
      </div>
    );
  };
  const itemHours = (type: ItemType, names: string[]) => names.map((name) => hoursBox(hoursKey(type, name), type, `Hours for ${name}`));
  // The one box of the add form keeps to its kind, whatever the name
  const oneKey = hoursKey(form.type, '');
  const open = (s: Step) => {
    const from = s === 'new' && required ? detail.suggested : null;
    const filled = { platforms: from?.platforms.join('\n') ?? '', sso: from?.sso ?? '', connectors: from?.connectors.join('\n') ?? '' };
    setPrefilled(Object.values(filled).some(Boolean));
    setForm({ ...blank, ...filled, on: localDate(), who: detail.contacts.length === 1 ? detail.contacts[0].id : '', item: s === 'Left out' ? canLeave[0]?.id ?? '' : '' });
    setBack(null);
    setWhy(null);
    setError('');
    setStep(s);
  };
  // Who agreed it isn't asked while a required SOW is being written up: that comes with the signature
  const askWho = step === 'new' ? !required : step === 'Not included' ? !!signed : step !== 'Agreed';

  const save = (e: React.FormEvent) => {
    e.preventDefault();
    const base = { happenedOn: form.on, agreedByContactId: askWho ? form.who || null : null };
    const counted = { itemType: form.type, item: form.item, quantity: form.quantity ? Number(form.quantity) : null };
    if (step === 'new') {
      const lines: NewLine[] = required ? [] : [{ ...base, kind: 'Signed' }];
      const agreed = (itemType: ItemType, item: string) => lines.push({ ...base, kind: 'Agreed', itemType, item, ...hoursOf(hoursKey(itemType, item), itemType) });
      each(form.platforms).forEach((item) => agreed('Platform', item));
      if (form.sso.trim()) agreed('SSO', form.sso.trim());
      if (form.devices) lines.push({ ...base, kind: 'Agreed', itemType: 'Devices', quantity: Number(form.devices) });
      if (form.extenders) lines.push({ ...base, kind: 'Agreed', itemType: 'Extenders', quantity: Number(form.extenders), ...hoursOf(hoursKey('Extenders', ''), 'Extenders') });
      each(form.connectors).forEach((item) => agreed('Connector', item));
      each(form.others).forEach((item) => agreed('Other', item));
      if (!lines.some((l) => l.kind === 'Agreed')) return setError('Add at least one thing they agreed to.');
      each(form.not).forEach((item) => lines.push({ ...base, kind: 'Not included', itemType: 'Other', item }));
      return void add(lines, 'SOW saved');
    }
    if (step === 'Signed') return void add([{ ...base, kind: step }], 'Marked as signed');
    if (step === 'Signed off') return void add([{ ...base, kind: step }], 'Work signed off');
    if (step === 'Not included') return void add([{ ...base, kind: step, itemType: 'Other', item: form.item }], 'Added to the SOW');
    if (step === 'Left out') {
      const was = inSow.find((l) => l.id === form.item);
      return was && void add([{ ...base, kind: step, itemType: was.itemType, item: was.item, reason: form.reason }], 'Added to the history');
    }
    const planned = hoursOf(oneKey, form.type);
    if (step === 'Agreed') return void add([{ ...base, kind: step, ...counted, ...planned }], 'Added to the SOW');
    if (step === 'Added') void add([{ ...base, kind: step, ...counted, ...planned, reason: form.reason }], 'Added to the SOW');
  };

  // Locked: only a "work signed off" can still be taken back. A signature goes after whatever rests on it
  const restsOnSignature = required ? live.some((l) => l.kind === 'Added' || l.kind === 'Left out' || l.kind === 'Signed off') : live.length > 1;
  const canTakeBack = (l: SowLine) =>
    current(l) && !l.takenBack && l.kind !== 'Taken back' && (locked ? l.kind === 'Signed off' : !(l.kind === 'Signed' && restsOnSignature));

  const newVersion = async () => {
    const ok = await confirmDialog({
      title: 'Start a new version?',
      message: "This copies what's in the SOW into a new version that isn't signed. Tasks that aren't completed are flagged as possibly out of date.",
      confirmLabel: 'Start a new version',
    });
    if (ok) await send('/versions', {}, 'New version started');
  };

  const counted = form.type === 'Devices' || form.type === 'Extenders';
  const text = (id: string, label: string, key: 'platforms' | 'connectors' | 'others' | 'not', placeholder: string) => (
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
  const titles: Record<Exclude<Step, null>, string> = { new: required ? 'The statement of work' : 'What they agreed to', Signed: 'Who signed it', Agreed: 'Add to the SOW', Added: 'Something they agreed to later', 'Left out': 'Something that was left out', 'Not included': "Something that isn't included", 'Signed off': 'They signed off the work' };

  return (
    <>
      <div className="card">
        <div className="card-header">
          <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
            <h3 ref={heading} tabIndex={-1}>What they agreed to</h3>
            <span className={`badge ${signed ? 'badge-green' : 'badge-amber'}`}>{signed ? 'Signed' : 'Not signed'}</span>
          </div>
          {canWrite && !step && (
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              {!locked && signed && (
                <>
                  <button type="button" className="btn" onClick={() => open('Added')}>Agreed later</button>
                  {canLeave.length > 0 && <button type="button" className="btn" onClick={() => open('Left out')}>Left out</button>}
                </>
              )}
              {!locked && !signed && created && <button type="button" className="btn" onClick={() => open('Agreed')}>Add an item</button>}
              {!locked && (signed || created) && <button type="button" className="btn" onClick={() => open('Not included')}>Not included</button>}
              {locked && <button type="button" className="btn" disabled={busy} onClick={() => void newVersion()}>Start a new version</button>}
              {!signed && created && <button type="button" className="btn btn-primary" onClick={() => open('Signed')}>Mark as signed</button>}
              {signed && !off && <button type="button" className="btn btn-primary" onClick={() => open('Signed off')}>Work signed off</button>}
              {required && !signed && !detail.override && (role === 'Admin' || role === 'Lead') && why === null && (
                <button type="button" className="btn" onClick={() => { setError(''); setWhy(''); }}>Go ahead without this</button>
              )}
            </div>
          )}
        </div>
        <div className="card-body">
          {error && <div className="alert-error" role="alert" style={{ marginBottom: 12 }}>{error}</div>}
          {locked && <p style={{ marginTop: 0 }}>Work on the tasks has started, so this version can&apos;t be changed.</p>}
          {detail.override && (
            <div className="alert-info" style={{ marginBottom: 12 }}>
              {detail.override.by} chose to go ahead without a signed SOW on {formatDateTime(detail.override.at)}: {detail.override.reason}
            </div>
          )}
          {why !== null && !step && (
            <form aria-label="Go ahead without this" style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}
              onSubmit={(e) => { e.preventDefault(); if (why.trim()) void send('/override', { reason: why.trim() }, 'Going ahead without a signed SOW'); }}>
              <input className="input" aria-label="Why go ahead without a signed SOW" placeholder="Why?" autoFocus required maxLength={500} value={why} onChange={(e) => setWhy(e.target.value)} />
              <button type="submit" className="btn btn-primary" disabled={busy}>Go ahead</button>
              <button type="button" className="btn" onClick={() => setWhy(null)}>Cancel</button>
            </form>
          )}
          {!signed && !created && !step && (
            <>
              <p style={{ marginTop: 0 }}>
                {required ? 'Nothing has been added yet. Add the statement of work here: the tasks are made from it.' : "Nothing has been added yet. Add what the customer signed for, and ORBIT checks it against what's really there."}
              </p>
              {canWrite && !locked && <button type="button" className="btn btn-primary" onClick={() => open('new')}>{required ? 'Add the SOW' : 'Add what they agreed to'}</button>}
            </>
          )}
          {step && askWho && detail.contacts.length === 0 && <div className="alert-info" style={{ marginBottom: 12 }}>This customer has no contacts yet. Add whoever agreed it to the customer first.</div>}
          {step && (
            <form onSubmit={save} aria-label={titles[step]} style={{ marginBottom: rows.length ? 18 : 0 }}>
              <h4 style={{ margin: '0 0 10px' }}>{titles[step]}</h4>
              {step === 'new' && prefilled && <p style={{ fontSize: 13, color: 'var(--muted)', margin: '0 0 10px' }}>Platforms, single sign-on and connectors are filled in from the SOW document. Check them.</p>}
              <div className="form-grid">
                {step === 'new' && (
                  <>
                    {required && (
                      <>
                        {text('sow-platforms', 'Platforms, one on each line', 'platforms', 'Snow Atlas')}
                        {itemHours('Platform', each(form.platforms))}
                        <div className="form-group full">
                          <label htmlFor="sow-sso">Single sign-on provider</label>
                          <input id="sow-sso" className="input" maxLength={200} placeholder="Entra ID" value={form.sso} onChange={(e) => patch({ sso: e.target.value })} />
                        </div>
                        {form.sso.trim() && hoursBox(hoursKey('SSO', form.sso.trim()), 'SSO', `Hours for ${form.sso.trim()}`)}
                      </>
                    )}
                    {required ? number('sow-extenders', 'Extenders', 'extenders') : number('sow-devices', 'Devices', 'devices')}
                    {required ? null : number('sow-extenders', 'Extenders', 'extenders')}
                    {form.extenders && hoursBox(hoursKey('Extenders', ''), 'Extenders', 'Hours for each Extender')}
                    {text('sow-connectors', 'Connectors, one on each line', 'connectors', 'Microsoft 365')}
                    {itemHours('Connector', each(form.connectors))}
                    {required && number('sow-devices', 'Devices', 'devices')}
                    {text('sow-others', 'Anything else, one on each line', 'others', 'Two days of training')}
                    {itemHours('Other', each(form.others))}
                    {text('sow-not', 'Not included, one on each line', 'not', 'Upgrading agents after sign-off')}
                  </>
                )}
                {(step === 'Added' || step === 'Agreed') && (
                  <>
                    <div className="form-group">
                      <label htmlFor="sow-type">What</label>
                      <Combobox id="sow-type" className="select" value={form.type} onChange={(e) => patch({ type: e.target.value as ItemType, item: '', quantity: '' })}>
                        <option value="Connector">Connector</option>
                        <option value="Devices">{step === 'Added' ? 'More devices' : 'Devices'}</option>
                        <option value="Extenders">{step === 'Added' ? 'More Extenders' : 'Extenders'}</option>
                        {required && (
                          <>
                            <option value="Platform">Platform</option>
                            <option value="SSO">Single sign-on</option>
                          </>
                        )}
                        <option value="Other">Something else</option>
                      </Combobox>
                    </div>
                    {counted ? number('sow-quantity', step === 'Added' ? 'How many more' : 'How many', 'quantity', true) : null}
                  </>
                )}
                {(((step === 'Added' || step === 'Agreed') && !counted) || step === 'Not included') && (
                  <div className="form-group">
                    <label htmlFor="sow-item">Name</label>
                    <input id="sow-item" className="input" required maxLength={200} value={form.item} onChange={(e) => patch({ item: e.target.value })} />
                  </div>
                )}
                {(step === 'Added' || step === 'Agreed') && hoursBox(oneKey, form.type, form.type === 'Extenders' ? 'Hours for each Extender' : 'Hours planned')}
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
                {askWho && (
                  <>
                    <div className="form-group">
                      <label htmlFor="sow-who">{step === 'new' || step === 'Signed' ? 'Signed by' : 'Agreed by'}</label>
                      <Combobox id="sow-who" className="select" value={form.who} onChange={(e) => patch({ who: e.target.value })}>
                        <option value="">Pick a contact</option>
                        {detail.contacts.map((c) => (
                          <option key={c.id} value={c.id}>{c.fullName}</option>
                        ))}
                      </Combobox>
                    </div>
                    <div className="form-group">
                      <label htmlFor="sow-on">On</label>
                      <input id="sow-on" className="input" type="date" required max={localDate()} min={step === 'new' || step === 'Signed' ? undefined : signed?.happenedOn} value={form.on} onChange={(e) => patch({ on: e.target.value })} />
                    </div>
                  </>
                )}
              </div>
              <p style={{ fontSize: 13, color: 'var(--muted)', margin: '4px 0 12px' }}>Once saved it can&apos;t be changed or deleted, by anybody. A mistake can be taken back, and both stay in the history.</p>
              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
                <button type="button" className="btn" onClick={() => { setStep(null); setError(''); }}>Cancel</button>
                <button type="submit" className="btn btn-primary" disabled={busy || (askWho && !form.who && step !== 'Not included')}>{busy ? 'Saving...' : 'Save'}</button>
              </div>
            </form>
          )}
          {defaults && created && !!detail.totalHours && (
            <p style={{ marginTop: 0 }}>
              Total time: <strong>{daysText(detail.totalHours)}</strong>, including tests and the other steps. The customer only sees the total.
            </p>
          )}
          {(signed || rows.length > 0) && (
            <table className="data-table">
              <thead><tr><th scope="col">What</th><th scope="col">Type</th>{defaults && <th scope="col">Hours</th>}<th scope="col">How it stands</th></tr></thead>
              <tbody>
                {rows.map((l) => {
                  const left = l.kind === 'Not included' ? undefined : leftOut.find((o) => same(o, l));
                  return (
                    <tr key={l.id}>
                      <td style={{ fontWeight: 600 }}>{nameOf(l)}</td>
                      <td>{typeName[l.itemType] ?? l.itemType}</td>
                      {defaults && (
                        <td>
                          {l.kind === 'Not included' || defaults[l.itemType] === undefined ? '—' : `${l.hours ?? defaults[l.itemType]} h${l.itemType === 'Extenders' ? ' each' : ''}`}
                        </td>
                      )}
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
              <thead><tr>{manyVersions && <th scope="col">Version</th>}<th scope="col">Date</th><th scope="col">What happened</th><th scope="col">Agreed by</th><th scope="col">Typed in by</th>{canWrite && <th scope="col"><span className="sr-only">Take back</span></th>}</tr></thead>
              <tbody>
                {detail.lines.map((l) => {
                  const was = l.takesBackId ? detail.lines.find((x) => x.id === l.takesBackId) : undefined;
                  return (
                    <tr key={l.id} style={l.takenBack ? { opacity: 0.65 } : undefined}>
                      {manyVersions && <td>{l.version ?? 1}</td>}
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
                      <td>{l.recordedBy || '—'}<div style={{ color: 'var(--muted)', fontSize: 13 }}>{formatDateTime(l.recordedAt)}</div></td>
                      {canWrite && (
                        <td style={{ textAlign: 'right' }}>
                          {canTakeBack(l) && back?.id !== l.id && (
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
