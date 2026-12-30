import { describe, expect, it } from 'vitest';
import { BILLING_SCHEDULES } from '../../data/accountFieldOptions';
import type { Account, AccountRenewal } from '../../types';
import { newRenewal, setProductAllocationCount, toggleProductAllocation } from './renewalEditing';

const account = { id: 'a1', name: 'Acme', billingSchedule: 'Not a schedule', deviceCount: 250 } as unknown as Account;

describe('renewal editing', () => {
  it('starts a renewal from the account, falling back to the first billing schedule', () => {
    const r = newRenewal(account, account);
    expect(r).toMatchObject({ accountId: 'a1', accountName: 'Acme', licenseCount: 250, outcome: 'Open', billingSchedule: BILLING_SCHEDULES[0] });
    expect(newRenewal(account, { ...account, billingSchedule: BILLING_SCHEDULES[1] }).billingSchedule).toBe(BILLING_SCHEDULES[1]);
  });

  it('ticks the SAM Intelligence line already, so renewing carries it over (issue #740)', () => {
    const line = (id: string, productName: string, endedAt?: string) => ({ id, accountId: 'a1', productName, endedAt }) as never;
    const products = [line('p1', 'SAM Intelligence'), line('p2', 'SAM Intelligence', '2026-01-01'), line('p3', 'Other')];
    expect(newRenewal(account, account, products).applicableProductIds).toEqual(['p1']);
  });

  it('starts a renewal at 0 licences when the account has no device count yet (issue #435)', () => {
    expect(newRenewal(account, { ...account, deviceCount: null }).licenseCount).toBe(0);
  });

  it('links a product with the total count, edits its count, and unlinks it', () => {
    let r: AccountRenewal = { ...newRenewal(account, account), licenseCount: 40 };
    r = toggleProductAllocation(r, 'p1');
    expect(r.applicableProductIds).toEqual(['p1']);
    expect(r.productAllocations).toEqual([{ productId: 'p1', licenseCount: 40 }]);
    r = setProductAllocationCount(toggleProductAllocation(r, 'p2'), 'p2', 7);
    expect(r.productAllocations).toEqual([{ productId: 'p1', licenseCount: 40 }, { productId: 'p2', licenseCount: 7 }]);
    r = toggleProductAllocation(r, 'p1');
    expect(r.applicableProductIds).toEqual(['p2']);
    expect(r.productAllocations).toEqual([{ productId: 'p2', licenseCount: 7 }]);
  });
});
