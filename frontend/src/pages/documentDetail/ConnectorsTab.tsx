import React from 'react';
import type { AccountProduct } from '../../types';

/** The customer's SIM connectors and their test results (read-only here). */
export const ConnectorsTab: React.FC<{ linkedProducts: AccountProduct[] }> = ({ linkedProducts }) => (
  <div className="card">
    <div className="card-header">
      <h3>SIM Connectors &amp; Product Tests ({linkedProducts.length})</h3>
    </div>
    <div className="card-body">
      <table className="data-table">
        <thead>
          <tr>
            <th>Product</th>
            <th>Product Set</th>
            <th>Schedule</th>
            <th>Passed Portal Test</th>
            <th>Passed Aggregation Test</th>
            <th>Testing Note</th>
          </tr>
        </thead>
        <tbody>
          {linkedProducts.map((p) => (
            <tr key={p.id}>
              <td style={{ fontWeight: 600 }}>{p.productName}</td>
              <td>{p.productSet}</td>
              <td>{p.schedule}</td>
              <td>
                <span className={`badge ${p.passedPortalTest ? 'badge-green' : 'badge-red'}`}>
                  {p.passedPortalTest ? 'Yes' : 'No'}
                </span>
              </td>
              <td>
                <span
                  className={`badge ${p.passedAggregationTest ? 'badge-green' : 'badge-red'}`}
                >
                  {p.passedAggregationTest ? 'Yes' : 'No'}
                </span>
              </td>
              <td>{p.testingNote}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  </div>
);
