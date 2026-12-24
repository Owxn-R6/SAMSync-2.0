import { useEffect, useState } from 'react';
import { apiJson } from '../api/client';
import { useReconnectCount } from '../api/connection';
import { useRole } from '../auth/RoleContext';

// Issue #485: problems (GET /api/problems) linked to a case, or affecting a customer.

export interface ProblemSummary {
  id: string;
  title: string;
  status: string;
  product?: string | null;
  ownerUserId?: string | null;
  ownerName?: string | null;
  caseCount: number;
  vendorCaseCount: number;
  customerCount: number;
  updatedAt: string;
}

export function useProblemList(query: string): ProblemSummary[] | null {
  const { role } = useRole();
  const reconnects = useReconnectCount();
  const [result, setResult] = useState<{ query: string; rows: ProblemSummary[] } | null>(null);
  useEffect(() => {
    let live = true;
    apiJson<ProblemSummary[]>(`/problems${query}`, role)
      .then((rows) => live && setResult({ query, rows: Array.isArray(rows) ? rows : [] }))
      .catch(() => live && setResult({ query, rows: [] }));
    return () => {
      live = false;
    };
  }, [query, role, reconnects]);
  return result?.query === query ? result.rows : null;
}
