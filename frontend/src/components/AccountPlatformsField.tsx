import { Trash2 } from 'lucide-react';
import { useState } from 'react';
import { allPlatforms, locationsFor, PLATFORMS, selectOptions } from '../data/accountFieldOptions';
import type { Account, AccountPlatform } from '../types';
import { Combobox } from './Combobox';

interface Props {
  draft: Account;
  patch: (fields: Partial<Account>) => void;
  canWrite: boolean;
}

/** A customer's platforms as chips, with rows to add, remove and pick the main one. */
export function AccountPlatformsField({ draft, patch, canWrite }: Props) {
  const rows = allPlatforms(draft);
  const unused = PLATFORMS.find((p) => !rows.some((r) => r.platform === p));

  const [refused, setRefused] = useState('');

  // The single platform fields always follow the main row
  const save = (next: AccountPlatform[]) => {
    setRefused('');
    const main = next.find((r) => r.isMain);
    patch({ platforms: next, platform: main?.platform ?? '', platformLocation: main?.location ?? '' });
  };
  // A change that would repeat another row isn't taken: the two would otherwise be merged without a word
  const change = (index: number, row: Partial<AccountPlatform>) => {
    const changed = { ...rows[index], ...row };
    if (rows.some((r, i) => i !== index && r.platform === changed.platform && r.location === changed.location)) {
      setRefused(`${[changed.platform, changed.location].filter(Boolean).join(' · ')} is already listed, so that row wasn't changed.`);
      return;
    }
    save(rows.map((r, i) => (i === index ? changed : r)));
  };
  const remove = (index: number) => {
    const next = rows.filter((_, i) => i !== index);
    save(next.some((r) => r.isMain) ? next : next.map((r, i) => ({ ...r, isMain: i === 0 })));
  };

  return (
    <fieldset className="form-group full" style={{ border: 0, padding: 0, margin: 0 }}>
      <legend>Platforms</legend>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginBottom: 6 }}>
        {rows.length === 0 && <span style={{ color: 'var(--muted)' }}>No platform</span>}
        {rows.map((r) => (
          <span key={`${r.platform}|${r.location}`} className="badge">
            {r.platform}
            {r.location && ` · ${r.location}`}
            {r.isMain && ' (main)'}
          </span>
        ))}
      </div>
      {canWrite && (
        <>
          {rows.map((r, i) => (
            <div key={i} style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 6, marginBottom: 6 }}>
              <Combobox className="select" aria-label={`Platform ${i + 1}`} value={r.platform}
                onChange={(e) => change(i, { platform: e.target.value, location: locationsFor(e.target.value).includes(r.location) ? r.location : '' })}>
                {selectOptions(PLATFORMS, r.platform).map((o) => (
                  <option key={o.value} value={o.value}>{o.label}</option>
                ))}
              </Combobox>
              <Combobox className="select" aria-label={`Location of platform ${i + 1}`} value={r.location}
                disabled={locationsFor(r.platform).length === 0} onChange={(e) => change(i, { location: e.target.value })}>
                <option value="">{locationsFor(r.platform).length === 0 ? 'Not applicable' : 'Select a location'}</option>
                {selectOptions(locationsFor(r.platform), r.location).map((o) => (
                  <option key={o.value} value={o.value}>{o.label}</option>
                ))}
              </Combobox>
              <label style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
                <input type="radio" name={`main-platform-${draft.id}`} checked={r.isMain}
                  onChange={() => save(rows.map((x, j) => ({ ...x, isMain: j === i })))} />
                Main
              </label>
              <button type="button" className="btn" aria-label={`Remove ${r.platform}`} onClick={() => remove(i)}>
                <Trash2 size={14} aria-hidden="true" />
              </button>
            </div>
          ))}
          {refused && <p role="alert" style={{ color: 'var(--red-fg)', margin: '0 0 6px' }}>{refused}</p>}
          {unused && (
            <button type="button" className="btn"
              onClick={() => save([...rows, { platform: unused, location: '', isMain: rows.length === 0 }])}>
              Add platform
            </button>
          )}
        </>
      )}
    </fieldset>
  );
}
