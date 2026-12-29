import React from 'react';
import { Link } from 'react-router-dom';
import { Account, AccountHealth, AccountRenewal, ConsultancyProject, SupportCase } from '../types';
import type { AccountTab } from '../pages/account/accountTables';
import { formatDate, localDate } from '../utils/localDate';
import { AccountHealthBadge } from './AccountHealthBadge';

const pounds = (n: number) => n.toLocaleString('en-GB', { style: 'currency', currency: 'GBP', maximumFractionDigits: 0 });

/** Issue #655: the facts people look for first, at the top of the customer page. Each opens its tab. */
export const CustomerSummaryStrip: React.FC<{
  account: Account;
  renewals: AccountRenewal[];
  cases: SupportCase[];
  projects: ConsultancyProject[];
  health: AccountHealth | undefined;
  /** Only finance roles are sent renewal values. */
  showValue: boolean;
  /** The page keeps its tab in state, so a link has to tell it too. */
  onOpen: (tab: AccountTab) => void;
}> = ({ account, renewals, cases, projects, health, showValue, onOpen }) => {
  const today = localDate(new Date());
  // The contract running now, or the next one to end
  const next = renewals.filter((r) => !r.expired && r.endDate >= today).sort((a, b) => a.endDate.localeCompare(b.endDate))[0];
  const items: { label: string; value: string; tab: AccountTab }[] = [
    { label: 'Contract end', value: next?.endDate || account.renewalDate ? formatDate(next?.endDate || account.renewalDate) : 'Not set', tab: 'renewals' },
    ...(showValue ? [{ label: 'Renewal value', value: next?.renewalValue != null ? pounds(next.renewalValue) : 'Not set', tab: 'renewals' as const }] : []),
    { label: 'Open cases', value: String(cases.filter((c) => c.isActive && !c.isVendorCase).length), tab: 'cases' },
    { label: 'Active projects', value: String(projects.filter((p) => p.status !== 'Completed').length), tab: 'consultancy' },
    { label: 'SAM Support', value: account.samSupportOwner || 'Not set', tab: 'intelligence' },
  ];
  return (
    <ul className="summary-strip" aria-label="Customer summary">
      {items.map((i) => (
        <li key={i.label}>
          <Link className="table-link" to={`?tab=${i.tab}`} replace onClick={() => onOpen(i.tab)}>
            <span className="summary-label">{i.label}</span>
            <strong>{i.value}</strong>
          </Link>
        </li>
      ))}
      {health && (
        <li>
          <AccountHealthBadge health={health} />
        </li>
      )}
    </ul>
  );
};
