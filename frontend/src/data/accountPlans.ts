// Issue #179: account plans and QBR cadence (GET /api/account-plans/...).

export const PLAN_KINDS = ['Goal', 'Objective', 'Risk', 'Opportunity', 'Stakeholder'] as const;
export type PlanKind = (typeof PLAN_KINDS)[number];

export const QBR_CADENCES: { months: number; label: string }[] = [
  { months: 1, label: 'Monthly' },
  { months: 3, label: 'Quarterly' },
  { months: 6, label: 'Every 6 months' },
  { months: 12, label: 'Yearly' },
];

export interface AccountPlanItem {
  id: string;
  kind: PlanKind;
  title: string;
  notes: string;
  ownerUserId?: string | null;
  ownerName?: string | null;
  /** yyyy-MM-dd */
  reviewDate?: string | null;
  reviewOverdue: boolean;
  consultancyProjectId?: string | null;
  consultancyProjectName?: string | null;
}

export interface AccountPlan {
  accountId: string;
  qbrCadenceMonths?: number | null;
  qbrOwnerUserId?: string | null;
  qbrOwnerName?: string | null;
  lastQbr?: string | null;
  nextQbrDue?: string | null;
  qbrOverdue: boolean;
  items: AccountPlanItem[];
}

/** An overdue QBR (kind "QBR") or plan review, from GET /api/account-plans/overdue. */
export interface OverduePlanEntry {
  accountId: string;
  accountName: string;
  kind: PlanKind | 'QBR';
  itemId?: string | null;
  title: string;
  ownerUserId?: string | null;
  ownerName?: string | null;
  dueDate: string;
}

export const cadenceLabel = (months?: number | null) =>
  months ? (QBR_CADENCES.find((c) => c.months === months)?.label ?? `Every ${months} months`) : 'Not tracked';

/** The accounts whose QBR is overdue, for the Accounts filter. */
export const overdueQbrAccounts = (rows: OverduePlanEntry[]) => new Set(rows.filter((r) => r.kind === 'QBR').map((r) => r.accountId));
