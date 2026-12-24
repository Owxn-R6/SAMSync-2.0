import React from 'react';
import { Link } from 'react-router-dom';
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
