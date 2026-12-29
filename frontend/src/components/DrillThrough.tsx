import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { FormDialog } from './FormDialog';
import { DrillRecord, showThem } from '../utils/drill';

// Issue #677: every number opens the records behind it. Where no list page has that filter, they're listed here.

export const RecordsPanel: React.FC<{ title: string; records: DrillRecord[]; note?: React.ReactNode; onClose: () => void }> = ({
  title,
  records,
  note,
  onClose,
}) => (
  <FormDialog title={`${title} (${records.length})`} onClose={onClose}>
    {note}
    <ul style={{ margin: 0, paddingLeft: 18 }}>
      {records.map((r) => (
        <li key={r.id}>{r.to ? <Link className="table-link" to={r.to} onClick={onClose}>{r.label}</Link> : r.label}</li>
      ))}
    </ul>
  </FormDialog>
);

interface RecordsButtonProps {
  /** What the number counts, in words: "customers affected by alerts". */
  what: string;
  count: number | string;
  /** With children, the name is this, else what they say. It has to hold the words shown (axe: label-content-name-mismatch). */
  label?: string;
  records: () => DrillRecord[];
  className?: string;
  children?: React.ReactNode;
  note?: React.ReactNode;
  onOpen?: () => void;
}

/** A number that opens a panel of its records. Nought has nothing to open, so it stays plain. */
export const RecordsButton: React.FC<RecordsButtonProps> = ({ what, count, label, records, className = 'count-link', children, note, onOpen }) => {
  const [open, setOpen] = useState(false);
  if (count === 0) return children ? <div className={className}>{children}</div> : <>0</>;
  return (
    <>
      <button
        type="button"
        className={className}
        aria-label={children ? label : showThem(count, what)}
        onClick={() => {
          onOpen?.();
          setOpen(true);
        }}
      >
        {children ?? count}
      </button>
      {open && <RecordsPanel title={what.charAt(0).toUpperCase() + what.slice(1)} records={records()} note={note} onClose={() => setOpen(false)} />}
    </>
  );
};
