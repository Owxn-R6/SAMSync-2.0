import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { useProblemList } from '../data/problems';

// Issue #485: problem badges on a case and on a customer's page.

/** "Part of problem X" on a case. */
export const ProblemBadges: React.FC<{ caseId: string }> = ({ caseId }) => {
  const problems = useProblemList(`?caseId=${encodeURIComponent(caseId)}`) ?? [];
  return (
    <>
      {problems.map((p) => (
        <Link key={p.id} to={`/problems/${p.id}`} className="badge badge-blue" title={`${p.status}: affects ${p.customerCount} customers`}>
          Part of problem {p.title}
        </Link>
      ))}
    </>
  );
};

interface ProblemMatch {
  id: string;
  rule: string;
  label: string;
  problemId: string;
  alsoSeenAt: number;
}

/** "Looks like problem X" on a case: a person links it or dismisses it, never automatic. */
export const ProblemMatchBanner: React.FC<{ caseId: string }> = ({ caseId }) => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const [result, setResult] = useState<{ caseId: string; rows: ProblemMatch[] } | null>(null);
  useEffect(() => {
    let live = true;
    apiJson<ProblemMatch[]>(`/problems/suggestions?caseId=${encodeURIComponent(caseId)}`, role)
      .then((rows) => live && setResult({ caseId, rows: Array.isArray(rows) ? rows : [] }))
      .catch(() => live && setResult({ caseId, rows: [] }));
    return () => {
      live = false;
    };
  }, [caseId, role]);

  const decide = async (m: ProblemMatch, decision: 'accept' | 'dismiss') => {
    try {
      await apiJson(`/problems/suggestions/${m.id}/${decision}`, role, { method: 'POST', body: decision === 'accept' ? {} : undefined });
      setResult((r) => r && { ...r, rows: r.rows.filter((x) => x.id !== m.id) });
      showToast(decision === 'accept' ? `Linked to problem ${m.label}` : 'Suggestion dismissed', 'success');
    } catch (err) {
      showToast(err instanceof Error ? err.message : "That didn't work.", 'error');
    }
  };

  if (result?.caseId !== caseId) return null;
  return (
    <>
      {result.rows.map((m) => (
        <div key={m.id} className="card" style={{ marginBottom: 16 }} role="status">
          <div className="card-body" style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
            <span>
              {m.rule === 'Recurring problem' ? 'A resolved problem may be coming back: ' : 'Looks like problem '}
              <Link className="table-link" to={`/problems/${m.problemId}`}>{m.label}</Link>
              {m.alsoSeenAt > 0 && `. Also seen at ${m.alsoSeenAt} customer${m.alsoSeenAt === 1 ? '' : 's'}`}
            </span>
            {can('cases:write') && (
              <>
                <button type="button" className="btn btn-sm btn-primary" onClick={() => void decide(m, 'accept')}>Link to this problem</button>
                <button type="button" className="btn btn-sm" onClick={() => void decide(m, 'dismiss')}>Dismiss</button>
              </>
            )}
          </div>
        </div>
      ))}
    </>
  );
};

/** How many open problems affect a customer, on their page. */
export const ProblemCount: React.FC<{ accountId: string }> = ({ accountId }) => {
  const problems = (useProblemList(`?accountId=${encodeURIComponent(accountId)}`) ?? []).filter((p) => p.status !== 'Resolved');
  if (problems.length === 0) return null;
  return (
    <Link to="/problems" className="badge badge-blue" title={problems.map((p) => p.title).join(', ')}>
      Part of {problems.length} open problem{problems.length === 1 ? '' : 's'}
    </Link>
  );
};
