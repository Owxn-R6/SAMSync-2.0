import React, { useEffect, useState } from 'react';
import { adminApi, ApiError } from '../../api/adminApi';

interface Rule {
  field?: string;
  op?: string;
  value?: string;
  values?: string[];
  all?: Rule[];
  any?: Rule[];
}

interface Clause {
  id: string;
  category: string;
  variant?: string;
  body?: string;
  cells?: string[];
  showWhen?: Rule;
  sowTypes: string[];
  legalReview: boolean;
}

const OPS: Record<string, string> = { equals: 'is', notEquals: 'is not', contains: 'includes', in: 'is one of' };

function words(rule: Rule): string {
  if (rule.all) return rule.all.map(words).join(' and ');
  if (rule.any) return `(${rule.any.map(words).join(' or ')})`;
  if (rule.op === 'isSet') return `${rule.field} is answered`;
  return `${rule.field} ${OPS[rule.op ?? ''] ?? rule.op} ${rule.values?.join(', ') ?? rule.value}`;
}

/** The SOW clause library, read only: it ships with Sync. */
export const ClauseLibraryTab: React.FC = () => {
  const [clauses, setClauses] = useState<Clause[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    adminApi
      .get<{ clauses: Clause[] }>('/api/document-studio/clause-library')
      .then((res) => setClauses(res.clauses ?? []))
      .catch((err) => setError(err instanceof ApiError ? err.message : 'Failed to load the clause library.'));
  }, []);

  if (error) return <div className="banner banner-info" role="alert">{error}</div>;
  if (!clauses) return <div className="banner banner-info">Loading clauses...</div>;

  return (
    <div>
      <p>Statement of Work wording, read only. Variants are separate clauses, each with its own rule.</p>
      {[...new Set(clauses.map((c) => c.category))].map((category) => {
        const rows = clauses.filter((c) => c.category === category);
        return (
          <details key={category} className="card" style={{ padding: 12, marginBottom: 10 }}>
            <summary>
              <strong>{category}</strong> ({rows.length})
            </summary>
            <table className="table">
              <thead>
                <tr>
                  <th>Id</th>
                  <th>Wording</th>
                  <th>Variant</th>
                  <th>Shows when</th>
                  <th>SOW types</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((c) => (
                  <tr key={c.id}>
                    <td>{c.id}</td>
                    <td>
                      {c.body ?? c.cells?.join(' | ')}
                      {c.legalReview && <div><span className="badge badge-amber">Needs legal review</span></div>}
                    </td>
                    <td>{c.variant ?? ''}</td>
                    <td>{c.showWhen ? words(c.showWhen) : 'Always'}</td>
                    <td>{c.sowTypes.join(', ')}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </details>
        );
      })}
    </div>
  );
};
