import { BILLING_SCHEDULES } from '../../data/accountFieldOptions';
import { Account, AccountRenewal } from '../../types';
import { localDate } from '../../utils/localDate';

/** A blank renewal for the account, starting today, with the account's schedule and device count. */
export function newRenewal(account: Account, draft: Account): AccountRenewal {
  const today = localDate();
  return {
    id: `ren-${Date.now()}`,
    accountId: account.id,
    accountName: account.name,
    billingSchedule: (BILLING_SCHEDULES as readonly string[]).includes(draft.billingSchedule)
      ? draft.billingSchedule
      : BILLING_SCHEDULES[0],
    dealLength: '1 Year',
    startDate: today,
    endDate: today,
    licenseCount: draft.deviceCount ?? 0,
    expired: false,
    noticeServed: false,
    note: '',
    applicableProductIds: [],
    productAllocations: [],
    ownerUserId: '',
    nextAction: '',
    nextActionDue: '',
    outcome: 'Open',
    serviceId: '',
    toldOn: '',
    answer: '',
  };
}

/** Links or unlinks a product; a newly linked one starts with the renewal's total license count. */
export function toggleProductAllocation(renewal: AccountRenewal, productId: string): AccountRenewal {
  const isIncluded = renewal.applicableProductIds.includes(productId);
  return {
    ...renewal,
    applicableProductIds: isIncluded
      ? renewal.applicableProductIds.filter((pid) => pid !== productId)
      : [...renewal.applicableProductIds, productId],
    productAllocations: isIncluded
      ? renewal.productAllocations.filter((a) => a.productId !== productId)
      : [...renewal.productAllocations, { productId, licenseCount: renewal.licenseCount || 0 }],
  };
}

export function setProductAllocationCount(renewal: AccountRenewal, productId: string, count: number): AccountRenewal {
  return {
    ...renewal,
    productAllocations: renewal.productAllocations.map((a) => (a.productId === productId ? { ...a, licenseCount: count } : a)),
  };
}
