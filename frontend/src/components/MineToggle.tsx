import React from 'react';

/** The "only what I own" quick filter on a list page. */
export const MineToggle: React.FC<{ id: string; label: string; checked: boolean; onChange: (checked: boolean) => void }> = ({
  id,
  label,
  checked,
  onChange,
}) => (
  <label htmlFor={id} style={{ display: 'flex', alignItems: 'center', gap: 8, fontWeight: 600 }}>
    <input id={id} type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
    {label}
  </label>
);
