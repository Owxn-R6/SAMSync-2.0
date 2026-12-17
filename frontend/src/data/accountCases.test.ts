import { describe, expect, it } from 'vitest';
import { SupportCase } from '../types';
import { casesForAccount } from './accountCases';

const c = (id: string, accountId: string, state: SupportCase['state'], openedAt: string): SupportCase =>
  ({ id, accountId, state, openedAt } as SupportCase);

describe('casesForAccount', () => {
  it("keeps only the customer's cases, open first, then newest first", () => {
    const result = casesForAccount(
      [
        c('closed-new', 'a1', 'Closed', '2026-12-10T00:00:00Z'),
        c('open-old', 'a1', 'Open', '2026-11-01T00:00:00Z'),
        c('other', 'a2', 'Open', '2026-12-15T00:00:00Z'),
        c('open-new', 'a1', 'Open', '2026-12-01T00:00:00Z'),
        c('waiting', 'a1', 'Awaiting Customer', '2026-12-16T00:00:00Z'),
      ],
      'a1'
    );
    expect(result.map((x) => x.id)).toEqual(['open-new', 'open-old', 'waiting', 'closed-new']);
  });

  it('returns nothing for a customer with no cases', () => {
    expect(casesForAccount([c('x', 'a2', 'Open', '')], 'a1')).toEqual([]);
  });
});
