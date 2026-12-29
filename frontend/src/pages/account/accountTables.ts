import { AccountContact, AccountProduct, AccountRenewal, ConsultancyProject, RenewalOutcome, SamDocument } from '../../types';
import { TableColumn } from '../../utils/tableControls';
import { formatDate } from '../../utils/localDate';

/** Every tab on a customer's page. A link can open any of them with ?tab=. */
export const ACCOUNT_TABS = [
  'summary',
  'plan',
  'renewals',
  'products',
  'consultancy',
  'intelligence',
  'snowatlas',
  'snowslm',
  'documents',
  'cases',
  'hot',
  'timeline',
] as const;

export type AccountTab = (typeof ACCOUNT_TABS)[number];

export const accountContactColumns: TableColumn<AccountContact>[] = [
  { key: 'name', label: 'Name', value: (c) => `${c.fullName} ${c.email ?? ''}` },
  { key: 'role', label: 'Role', value: (c) => c.accountPermission },
  { key: 'flag', label: 'Flag', value: (c) => (c.flagOnHealthcheck ? '90d+' : 'Active') },
];

export const OUTCOME_BADGE: Record<RenewalOutcome, string> = {
  Open: 'badge-blue',
  Renewed: 'badge-green',
  'At risk': 'badge-amber',
  Lost: 'badge-red',
  Deferred: 'badge-gray',
};

export const linkedRenewal = (renewals: AccountRenewal[], p: AccountProduct) =>
  renewals.find((r) => r.id === p.renewalId || r.applicableProductIds.includes(p.id));

export const accountProductColumns = (renewals: AccountRenewal[]): TableColumn<AccountProduct>[] => [
  { key: 'product', label: 'Product', value: (p) => p.productName },
  { key: 'set', label: 'Product Set', value: (p) => p.productSet },
  { key: 'oref', label: 'Order Reference', value: (p) => p.orderReference },
  {
    key: 'renewal',
    label: 'Covered By Renewal',
    value: (p) => {
      const r = linkedRenewal(renewals, p);
      return r ? `${r.startDate} ${r.endDate} ${r.expired ? 'Expired' : 'Active'}` : 'Unlinked';
    },
    filterValue: (p) => {
      const r = linkedRenewal(renewals, p);
      return r ? `${formatDate(r.startDate)} ${formatDate(r.endDate)} ${r.expired ? 'Expired' : 'Active'}` : 'Unlinked';
    },
  },
  {
    key: 'licenses',
    label: 'Allocated Licenses',
    type: 'number',
    value: (p) => {
      const r = linkedRenewal(renewals, p);
      return r ? r.productAllocations.find((a) => a.productId === p.id)?.licenseCount ?? r.licenseCount : null;
    },
  },
  {
    key: 'tests',
    label: 'Portal / Agg Test',
    value: (p) => `Portal: ${p.passedPortalTest ? 'Yes' : 'No'} Agg: ${p.passedAggregationTest ? 'Yes' : 'No'}`,
  },
];

export const accountProjectColumns: TableColumn<ConsultancyProject>[] = [
  { key: 'name', label: 'Project Name', value: (p) => p.projectName },
  { key: 'type', label: 'Type', value: (p) => p.workType },
  { key: 'consultant', label: 'Consultant', value: (p) => p.consultant },
  { key: 'status', label: 'Status', value: (p) => p.status },
  { key: 'booked', label: 'Booked', value: (p) => p.bookedDate, type: 'date' },
  { key: 'chargeable', label: 'Chargeable', value: (p) => (p.chargeable ? 'Yes' : 'No') },
];

export const accountDocColumns: TableColumn<SamDocument>[] = [
  { key: 'name', label: 'Document Name', value: (d) => d.documentName },
  { key: 'format', label: 'Format', value: (d) => d.format },
  { key: 'project', label: 'Project', value: (d) => d.projectName },
  { key: 'consultant', label: 'Consultant', value: (d) => d.consultant },
  { key: 'status', label: 'Status', value: (d) => d.status },
  { key: 'date', label: 'Date', value: (d) => d.documentDate, type: 'date' },
];
