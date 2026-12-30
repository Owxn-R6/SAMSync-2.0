import { useState } from 'react';
import { Combobox } from './Combobox';

export interface HandoverPreview {
  /** canLeave: it may stay with them and be flagged in Sync (issue #782). Missing on an older server */
  items: { type: string; id: string; kind: string; label: string; canKeep: boolean; canLeave?: boolean }[];
  people: { id: string; fullName: string; kinds: string[] }[];
}

export interface HandoverChoice {
  type: string;
  id: string;
  toUserId: string;
}

interface Props {
  name: string;
  teamName: string;
  preview: HandoverPreview;
  /** Set when they're leaving rather than moving team: what the button does */
  leaving?: 'Switch off' | 'Archive';
  onCancel: () => void;
  onConfirm: (handovers: HandoverChoice[]) => void;
}

/** Projects stay in their name and are flagged */
const flags = (i: { kind: string; canLeave?: boolean }) => !!i.canLeave && (i.kind === 'projects' || i.kind === 'projectCjt');

/** A team move or a leaver: pick who takes each piece of open work before the change is saved. */
export function TeamHandover({ name, teamName, preview: { items, people }, leaving, onCancel, onConfirm }: Props) {
  const [chosen, setChosen] = useState<Record<string, string>>({});
  const key = (i: { type: string; id: string }) => `${i.type}:${i.id}`;
  const takers = (kind: string) => people.filter((p) => p.kinds.includes(kind));
  // What can't stay with them needs a new owner, unless nobody at all could take it
  const missing = items.filter((i) => !i.canKeep && !i.canLeave && takers(i.kind).length > 0 && !chosen[key(i)]).length;

  return (
    <>
      <p>
        {leaving ? (
          <>
            {name} has open work and will lose access to both Sync and ORBIT. Choose who takes it over. Anything you leave
            stays in their name, and projects are flagged until somebody takes them.
          </>
        ) : (
          <>
            {name} has open work. Choose who takes it over before the move to {teamName || 'no team'} is saved. Finished work
            keeps their name.
          </>
        )}
      </p>
      <div className="field">
        <label htmlFor="handover-all">Give everything to</label>
        <Combobox
          id="handover-all"
          value=""
          onChange={(e) => {
            const person = people.find((p) => p.id === e.target.value);
            if (!person) return;
            setChosen((now) => ({ ...now, ...Object.fromEntries(items.filter((i) => person.kinds.includes(i.kind)).map((i) => [key(i), person.id])) }));
          }}
        >
          <option value="">Choose a person</option>
          {people.filter((p) => items.some((i) => p.kinds.includes(i.kind))).map((p) => <option key={p.id} value={p.id}>{p.fullName}</option>)}
        </Combobox>
      </div>
      {items.map((i) => (
        <div className="field" key={key(i)}>
          <label htmlFor={key(i)}>{i.label}</label>
          <Combobox id={key(i)} value={chosen[key(i)] ?? ''} onChange={(e) => setChosen((now) => ({ ...now, [key(i)]: e.target.value }))}>
            <option value="">
              {flags(i) && (leaving || !i.canKeep) ? 'Leave and flag' : i.canKeep || i.canLeave ? `Leave with ${name}` : takers(i.kind).length ? 'Choose a person' : 'Nobody can take this'}
            </option>
            {takers(i.kind).map((p) => <option key={p.id} value={p.id}>{p.fullName}</option>)}
          </Combobox>
        </div>
      ))}
      <div className="modal-footer">
        <button type="button" className="btn" onClick={onCancel}>Back</button>
        <button
          type="button"
          className="btn btn-primary"
          disabled={missing > 0}
          onClick={() => onConfirm(items.filter((i) => chosen[key(i)]).map((i) => ({ type: i.type, id: i.id, toUserId: chosen[key(i)] })))}
        >
          {leaving ?? 'Move and hand over'}
        </button>
      </div>
    </>
  );
}
