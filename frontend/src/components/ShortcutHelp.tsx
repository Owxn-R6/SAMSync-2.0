import React, { useState } from 'react';
import { X } from 'lucide-react';
import { setSingleKeys, singleKeysOn } from '../hooks/useKeyShortcuts';

interface Shortcut { keys: string; does: string }

const ALWAYS: Shortcut[] = [
  { keys: 'Ctrl K (Cmd K)', does: 'Search and jump to a customer, project, case or page' },
  { keys: 'Ctrl S (Cmd S)', does: 'Save changes on a record’s page' },
  { keys: 'Ctrl Enter', does: 'Post a note' },
  { keys: 'Esc', does: 'Close a dialog, drawer or search' },
];

/** The searchable list of shortcuts, with the switch for the single-key ones. Focus and Escape come from utils/dialogFocus. */
export const ShortcutHelp: React.FC<{ pages: { letter: string; label: string }[]; onClose: () => void }> = ({ pages, onClose }) => {
  const [query, setQuery] = useState('');
  const [on, setOn] = useState(singleKeysOn);
  const single: Shortcut[] = [
    { keys: '?', does: 'Show keyboard shortcuts' },
    ...pages.map((p) => ({ keys: `G then ${p.letter.toUpperCase()}`, does: `Go to ${p.label}` })),
  ];
  const q = query.trim().toLowerCase();
  const rows = [...single.map((s) => ({ ...s, off: !on })), ...ALWAYS.map((s) => ({ ...s, off: false }))].filter(
    (s) => s.does.toLowerCase().includes(q) || s.keys.toLowerCase().includes(q)
  );

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="Keyboard shortcuts" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h3>Keyboard shortcuts</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <div className="modal-body">
          <input
            type="search"
            className="input"
            style={{ width: '100%' }}
            aria-label="Search shortcuts"
            placeholder="Search shortcuts"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
          />
          {rows.length === 0 ? (
            <p>No shortcuts match.</p>
          ) : (
            <ul style={{ listStyle: 'none', padding: 0, display: 'flex', flexDirection: 'column', gap: 8 }}>
              {rows.map((s) => (
                <li key={s.keys} style={{ display: 'flex', justifyContent: 'space-between', gap: 12 }}>
                  <span>{s.does}{s.off && <span style={{ color: 'var(--muted)' }}> (off)</span>}</span>
                  <span className="kbd">{s.keys}</span>
                </li>
              ))}
            </ul>
          )}
          {/* A button, not a checkbox: a changed field would make Escape ask about unsaved changes */}
          <button
            type="button"
            role="switch"
            aria-checked={on}
            aria-label="Single-key shortcuts"
            className="btn btn-ghost btn-sm"
            onClick={() => {
              setSingleKeys(!on);
              setOn(!on);
            }}
          >
            Single-key shortcuts: {on ? 'On' : 'Off'}
          </button>
        </div>
      </div>
    </div>
  );
};
