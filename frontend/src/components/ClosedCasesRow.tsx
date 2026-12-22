import React from 'react';

/** The last row of a case table while closed cases are hidden: "N closed cases", click to show them. */
export const ClosedCasesRow: React.FC<{ count: number; colSpan: number; onShow: () => void; recentOnly?: boolean }> = ({
  count,
  colSpan,
  onShow,
  recentOnly,
}) =>
  count === 0 ? null : (
    <tr className="closed-cases-row">
      <td colSpan={colSpan} style={{ textAlign: 'center' }}>
        <button type="button" className="btn btn-ghost btn-sm" onClick={onShow}>
          {count} {recentOnly ? 'recently ' : ''}closed case{count === 1 ? '' : 's'}: click to show{recentOnly ? ' all closed' : ''}
        </button>
      </td>
    </tr>
  );
