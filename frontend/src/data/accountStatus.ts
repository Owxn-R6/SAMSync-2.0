import { Account } from '../types';
import { formatDate } from '../utils/localDate';

/** Which accounts the Accounts list shows. Retired customers are hidden unless asked for. */
export type AccountStatusFilter = 'active' | 'retired' | 'all';

export const ACCOUNT_STATUS_FILTERS: { value: AccountStatusFilter; label: string }[] = [
  { value: 'active', label: 'Active' },
  { value: 'retired', label: 'Retired' },
  { value: 'all', label: 'All' },
];

/** Most a retire reason can be. KEEP IN STEP with AccountsController.MaxRetireReasonLength. */
export const MAX_RETIRE_REASON_LENGTH = 500;

export function matchesStatus(account: Account, filter: AccountStatusFilter): boolean {
  if (filter === 'all') return true;
  return filter === 'retired' ? Boolean(account.isRetired) : !account.isRetired;
}

/** "Retired 15 Dec 2026 by Samira Patel", for the badge's tooltip and the banner. */
export function retiredSummary(account: Account): string {
  if (!account.isRetired) return '';
  const date = formatDate(account.retiredAt);
  return ['Retired', date === '—' ? '' : date, account.retiredBy ? `by ${account.retiredBy}` : ''].filter(Boolean).join(' ');
}
