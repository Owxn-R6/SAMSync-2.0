import React from 'react';
import type { AccountContact, SamDocument } from '../../types';
import { formatDate } from '../../utils/localDate';

interface Props {
  draft: SamDocument;
  linkedContacts: AccountContact[];
}

/** Contact imports and the customer's users (read-only here). */
export const UsersTab: React.FC<Props> = ({ draft, linkedContacts }) => (
  <div>
    <div className="card">
      <div className="card-header">
        <h3>Contact Imports ({draft.contactImports.length})</h3>
      </div>
      <div className="card-body">
        <table className="data-table">
          <thead>
            <tr>
              <th>Import Name</th>
              <th>Import File</th>
              <th>Status</th>
              <th>Imported Records</th>
              <th>Failed Records</th>
            </tr>
          </thead>
          <tbody>
            {draft.contactImports.map((ci) => (
              <tr key={ci.id}>
                <td style={{ fontWeight: 600 }}>{ci.importName}</td>
                <td>{ci.importFile}</td>
                <td>
                  <span className="badge badge-green">{ci.status}</span>
                </td>
                <td>{ci.importedRecords}</td>
                <td>{ci.failedRecords}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>

    <div className="card">
      <div className="card-header">
        <h3>Users / Contacts ({linkedContacts.length})</h3>
      </div>
      <div className="card-body">
        <table className="data-table">
          <thead>
            <tr>
              <th>Full Name</th>
              <th>Application Username</th>
              <th>Email</th>
              <th>Flag on HC (90d+)</th>
              <th>Application Role</th>
              <th>Last Activity</th>
            </tr>
          </thead>
          <tbody>
            {linkedContacts.map((c) => (
              <tr key={c.id}>
                <td style={{ fontWeight: 600 }}>{c.fullName}</td>
                <td>{c.applicationUsername}</td>
                <td>{c.email}</td>
                <td>
                  <span
                    className={`badge ${c.flagOnHealthcheck ? 'badge-amber' : 'badge-green'}`}
                  >
                    {c.flagOnHealthcheck ? 'Yes' : 'No'}
                  </span>
                </td>
                <td>{c.applicationRole}</td>
                <td>{formatDate(c.lastActivityDate)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  </div>
);
