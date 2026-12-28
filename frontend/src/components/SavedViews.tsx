import React, { useState } from 'react';
import { useRole } from '../auth/RoleContext';
import { Combobox } from './Combobox';
import { confirmDialog } from './confirmDialog';

interface SavedView<T> {
  name: string;
  state: T;
}

// shortcut: views live in this browser only, move to a per-user API table if people need them on other devices.
function storageKey(userId: string, page: string): string {
  return `samsync_saved_views:${userId}:${page}`;
}

function loadViews<T>(userId: string, page: string): SavedView<T>[] {
  try {
    const parsed: unknown = JSON.parse(window.localStorage.getItem(storageKey(userId, page)) ?? '[]');
    return Array.isArray(parsed)
      ? parsed.filter((v): v is SavedView<T> => typeof v?.name === 'string' && typeof v?.state === 'object' && v.state !== null)
      : [];
  } catch {
    return [];
  }
}

interface Props<T> {
  /** Which list the views belong to, e.g. "accounts". */
  page: string;
  /** The list's current filters, saved as-is. */
  current: T;
  onApply: (state: T) => void;
}

/** Personal named filter sets for a list page, kept per user in this browser. */
export function SavedViews<T>({ page, current, onApply }: Props<T>): React.ReactElement {
  const { user } = useRole();
  const userId = user?.id ?? 'local';
  const [, rerender] = useState(0);
  const views = loadViews<T>(userId, page);
  const [selected, setSelected] = useState('');

  const persist = (next: SavedView<T>[]) => {
    try {
      window.localStorage.setItem(storageKey(userId, page), JSON.stringify(next));
    } catch {
      window.alert('This browser would not save the view. Check that site storage is allowed.');
    }
    rerender((v) => v + 1);
  };

  const askName = (message: string, initial = ''): string | null => {
    const name = window.prompt(message, initial)?.trim();
    return name ? name.slice(0, 60) : null;
  };

  const save = () => {
    const name = askName('Name this view');
    if (!name) return;
    persist([...views.filter((v) => v.name !== name), { name, state: current }]);
    setSelected(name);
  };

  const rename = () => {
    const name = askName('Rename view', selected);
    if (!name || name === selected) return;
    persist(views.filter((v) => v.name !== name).map((v) => (v.name === selected ? { ...v, name } : v)));
    setSelected(name);
  };

  const remove = async () => {
    if (!(await confirmDialog({ title: 'Delete saved view?', message: `The saved view "${selected}" will be deleted. This can't be undone.`, confirmLabel: 'Delete', danger: true }))) return;
    persist(views.filter((v) => v.name !== selected));
    setSelected('');
  };

  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
      <Combobox
        className="select"
        aria-label="Saved views"
        style={{ width: 'auto' }}
        value={selected}
        onChange={(e) => {
          setSelected(e.target.value);
          const view = views.find((v) => v.name === e.target.value);
          if (view) onApply(view.state);
        }}
      >
        <option value="">{views.length ? 'Saved views' : 'No saved views'}</option>
        {views.map((v) => (
          <option key={v.name} value={v.name}>
            {v.name}
          </option>
        ))}
      </Combobox>
      <button type="button" className="btn" onClick={save}>
        Save view
      </button>
      {selected && (
        <>
          <button type="button" className="btn" onClick={rename}>
            Rename
          </button>
          <button type="button" className="btn" onClick={remove}>
            Delete
          </button>
        </>
      )}
    </div>
  );
}
