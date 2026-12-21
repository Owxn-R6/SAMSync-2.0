import React from 'react';

/** The last row of a case table while closed cases are hidden: "N closed cases", click to show them. */
export const ClosedCasesRow: React.FC<{ count: number; colSpan: number; onShow: () => void }> = ({ count, colSpan, onShow }) =>
  count === 0 ? null : (
    <tr className="closed-cases-row">
      <td colSpan={colSpan} style={{ textAlign: 'center' }}>
        <button type="button" className="btn btn-ghost btn-sm" onClick={onShow}>
          {count} closed case{count === 1 ? '' : 's'}: click to show
        </button>
      </td>
    </tr>
  );
