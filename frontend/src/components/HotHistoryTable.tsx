import React from 'react';
import { describeDuration } from '../data/hotCustomers';
import { HotCustomerPeriod } from '../types';
import { formatTableDate } from '../utils/tableControls';

const sub = { fontSize: 12, color: 'var(--muted)' } as const;

/** A customer's HOT spells, newest first: when and why they were made HOT, how it was resolved, and how long it lasted. */
export const HotHistoryTable: React.FC<{ history: HotCustomerPeriod[] }> = ({ history }) =>
  history.length === 0 ? (
    <p className="page-desc">No HOT history recorded yet.</p>
  ) : (
    <table className="data-table">
      <thead>
        <tr>
          <th>Made HOT</th>
          <th>Why</th>
          <th>Taken off HOT</th>
          <th>Resolution</th>
          <th>Length</th>
        </tr>
      </thead>
      <tbody>
        {history.map((h) => (
          <tr key={h.id}>
            <td>
              {h.startedAt ? formatTableDate(h.startedAt) : 'Not recorded'}
              {(h.startedBy || h.levelAtStart) && (
                <div style={sub}>{[h.levelAtStart, h.startedBy && `by ${h.startedBy}`].filter(Boolean).join(' · ')}</div>
              )}
            </td>
            <td style={{ whiteSpace: 'pre-wrap' }}>{h.reason || <span style={sub}>No reason recorded</span>}</td>
            <td>
              {h.endedAt ? formatTableDate(h.endedAt) : 'Still HOT'}
              {h.endedBy && <div style={sub}>by {h.endedBy}</div>}
            </td>
            <td style={{ whiteSpace: 'pre-wrap' }}>{h.resolution || (h.endedAt ? <span style={sub}>None given</span> : '')}</td>
            <td>{describeDuration(h)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
