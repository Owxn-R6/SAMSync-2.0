import { Account, AccountContact, AccountProduct } from '../../types';
import { localDate } from '../../utils/localDate';

/** An empty contact for the New Contact drawer. */
export function newContact(accountId: string): AccountContact {
  const today = localDate();
  return {
    id: `cnt-${Date.now()}`,
    accountId,
    fullName: '',
    email: '',
    applicationUsername: '',
    applicationRole: 'User',
    accountPermission: 'User',
    inviteDate: today,
    lastActivityDate: today,
    flagOnHealthcheck: false,
    isLeadContact: false,
  };
}

/** An empty product for the Add Account Product drawer. */
export function newProduct(account: Account, schedule: AccountProduct['schedule'] | undefined): AccountProduct {
  return {
    id: `ap-${Date.now()}`,
    accountId: account.id,
    accountName: account.name,
    productName: '',
    productSet: '',
    productVendor: '',
    orderReference: '',
    schedule: schedule || 'Annual',
    passedAggregationTest: true,
    passedPortalTest: true,
    testingNote: '',
  };
}
