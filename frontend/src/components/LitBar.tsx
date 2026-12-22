import React from 'react';

// A count out of a total as a bar: deep purple building to a lit tip where the count ends. Styles are .lit-bar in styles.css.
// Decorative: the number and its "of N" line say the same thing in words.
export const LitBar: React.FC<{ value: number; total: number }> = ({ value, total }) => {
  const pct = total > 0 ? Math.min(100, Math.max(0, (100 * value) / total)) : 0;
  return (
    <span className="lit-bar" aria-hidden="true">
      {pct > 0 && <span className="lit-bar-fill" style={{ width: `${pct}%` }} />}
    </span>
  );
};
