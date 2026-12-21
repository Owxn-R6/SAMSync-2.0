import { SupportCase } from '../types';
import { TableColumn } from '../utils/tableControls';

/** "Updated": when the case was last actioned. Older API builds only send ServiceNow's time. */
export const caseLastUpdated = (c: SupportCase): string => c.lastUpdatedAt || c.updatedOnSn || '';

const col = (key: string, label: string, value: TableColumn<SupportCase>['value'], type?: TableColumn<SupportCase>['type']) =>
  ({ key, label, value, type }) as TableColumn<SupportCase>;

export const caseNumberColumn = col('caseNumber', 'Case Number', (c) => c.caseNumber);
export const caseCreatedColumn = col('created', 'Created', (c) => c.openedAt, 'date');
export const caseUpdatedColumn = col('updated', 'Updated', caseLastUpdated, 'date');
/**
 * A ServiceNow case whose customer isn't mapped on the ServiceNow account mappings page yet. These stay out of the
 * main case lists until the account is mapped. Flexera cases have no per-customer mapping, so they always show.
 */
export const isUnmappedServiceNowCase = (c: SupportCase): boolean => c.caseSource === 'ServiceNow' && !c.accountId;

/** The vendor case (e.g. a Flexera case) whose number is this reference, if SAMSync has it. */
export const findVendorCase = (cases: SupportCase[], ref: string): SupportCase | undefined =>
  ref ? cases.find((c) => c.isVendorCase && c.caseNumber === ref) : undefined;

export const caseCustomerRefColumn = col('customerRef', 'Vendor Reference', (c) => c.customerReference ?? '');

/** The Cases page. */
export const caseListColumns: TableColumn<SupportCase>[] = [
  caseNumberColumn,
  col('customer', 'Customer', (c) => c.accountName),
  caseCustomerRefColumn,
  col('contact', 'Contact', (c) => c.contactName),
  col('description', 'Short Description', (c) => c.shortDescription),
  col('assigned', 'Assigned User', (c) => c.assignedUser),
  col('state', 'State', (c) => c.state),
  col('priority', 'Priority', (c) => c.priority),
  col('status', 'Status', (c) => (c.isActive ? 'Active' : 'Closed')),
  caseCreatedColumn,
  caseUpdatedColumn,
];

/** The Cases tab on an account: the customer is the account itself. */
export const accountCaseColumns: TableColumn<SupportCase>[] = [
  caseNumberColumn,
  caseCustomerRefColumn,
  col('description', 'Short Description', (c) => c.shortDescription),
  col('contact', 'Contact', (c) => c.contactName),
  col('assigned', 'Assigned User', (c) => c.assignedUser),
  col('state', 'State', (c) => c.state),
  col('priority', 'Priority', (c) => c.priority),
  caseCreatedColumn,
  caseUpdatedColumn,
];
