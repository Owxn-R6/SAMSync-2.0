import { orgTree, type OrgNode } from '../data/accountHierarchy';
import type { AccountContact } from '../types';

const Branch = ({ nodes, onEdit }: { nodes: OrgNode[]; onEdit: (c: AccountContact) => void }) => (
  <ul style={{ listStyle: 'none', margin: 0, paddingLeft: 16 }}>
    {nodes.map(({ contact: c, reports }) => (
      <li key={c.id} style={{ margin: '4px 0' }}>
        <button type="button" style={{ background: 'none', border: 0, padding: 0, font: 'inherit', color: 'var(--accent, inherit)', cursor: 'pointer' }} onClick={() => onEdit(c)}>
          {c.fullName}
        </button>
        {(c.applicationRole || c.stakeholderRole) && (
          <span style={{ fontSize: 11.5, color: 'var(--muted)', marginLeft: 6 }}>{[c.applicationRole, c.stakeholderRole].filter(Boolean).join(' · ')}</span>
        )}
        {reports.length > 0 && <Branch nodes={reports} onEdit={onEdit} />}
      </li>
    ))}
  </ul>
);

/** Issue #556: the account's contacts by who they report to. Shows once anyone has a "Reports to" set. */
export function ContactOrgTree({ contacts, onEdit }: { contacts: AccountContact[]; onEdit: (c: AccountContact) => void }) {
  if (!contacts.some((c) => c.reportsToContactId && contacts.some((m) => m.id === c.reportsToContactId))) return null;
  return (
    <div className="card">
      <div className="card-header">
        <h3>Org chart</h3>
      </div>
      <div className="card-body" style={{ fontSize: 13 }}>
        <Branch nodes={orgTree(contacts)} onEdit={onEdit} />
      </div>
    </div>
  );
}
