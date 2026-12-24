import { SupportCase } from '../types';
import { TableColumn } from '../utils/tableControls';

/** "Updated": when the case was last actioned. Older API builds only send ServiceNow's time. */
export const caseLastUpdated = (c: SupportCase): string => c.lastUpdatedAt || c.updatedOnSn || '';

const col = (
  key: string,
  label: string,
  value: TableColumn<SupportCase>['value'],
  type?: TableColumn<SupportCase>['type']
) => ({ key, label, value, type }) as TableColumn<SupportCase>;

export const caseNumberColumn = col('caseNumber', 'Case Number', (c) => c.caseNumber);
export const caseCreatedColumn = col('created', 'Created', (c) => c.openedAt, 'date');
export const caseUpdatedColumn = col('updated', 'Updated', caseLastUpdated, 'date');
/** The States that close a case. */
export const isClosedState = (state: string): boolean => state === 'Resolved' || state === 'Closed';

/**
 * A ServiceNow case whose customer isn't mapped on the ServiceNow account mappings page yet. These stay out of the
 * main case lists until the account is mapped. Flexera cases have no per-customer mapping, so they always show.
 */
export const isUnmappedServiceNowCase = (c: SupportCase): boolean => c.caseSource === 'ServiceNow' && !c.accountId;

/**
 * A case number inside a Vendor Reference field. People add a second reference after the first, often with a note:
 * "05137938 / 05140127", "04337124/ New one- 04970041", "04797663 - NEW 02971515". So the references are the numbers
 * in the text (5+ digits, optionally prefixed with letters, such as SCCS0024413), not whatever sits between slashes.
 */
const VENDOR_REF = /[A-Za-z]*\d{5,}/g;

/** The field split into plain text and references, in order, so each reference can be linked where it stands. */
export const vendorRefParts = (text: string | undefined | null): { text: string; isRef: boolean }[] => {
  const value = text ?? '';
  const parts: { text: string; isRef: boolean }[] = [];
  let last = 0;
  for (const match of value.matchAll(VENDOR_REF)) {
    if (match.index > last) parts.push({ text: value.slice(last, match.index), isRef: false });
    parts.push({ text: match[0], isRef: true });
    last = match.index + match[0].length;
  }
  if (last < value.length) parts.push({ text: value.slice(last), isRef: false });
  return parts;
};

/** The distinct references in a Vendor Reference field. */
export const vendorRefsIn = (text: string | undefined | null): string[] => [
  ...new Set(
    vendorRefParts(text)
      .filter((p) => p.isRef)
      .map((p) => p.text)
  ),
];

/** The vendor case (e.g. a Flexera case) whose number is this reference, if SAMSync has it. */
export const findVendorCase = (cases: SupportCase[], ref: string): SupportCase | undefined =>
  ref ? cases.find((c) => c.isVendorCase && c.caseNumber === ref) : undefined;

/**
 * Issue #484: the other side of a vendor link: a vendor case's customer cases, or a customer case's vendor cases. Found
 * where either case's Vendor Reference gives the other's number, or where someone linked them by hand (manual: can be
 * unlinked; a link from the reference stays until the reference changes in ServiceNow).
 */
export const linkedCases = (c: SupportCase, cases: SupportCase[]): { linked: SupportCase; manual: boolean }[] => {
  const manual = new Set(c.linkedCaseIds ?? []);
  const mine = vendorRefsIn(c.customerReference);
  return cases
    .filter(
      (o) =>
        o.id !== c.id &&
        o.isVendorCase !== c.isVendorCase &&
        (manual.has(o.id) ||
          mine.includes(o.caseNumber) ||
          // includes() first: the parse only runs on the few references that could match
          (!!c.caseNumber && !!o.customerReference?.includes(c.caseNumber) && vendorRefsIn(o.customerReference).includes(c.caseNumber)))
    )
    .map((linked) => ({ linked, manual: manual.has(linked.id) }));
};

/** Issue #141: the AI summary's top suggested next action. */
export const caseNextAction = (c: SupportCase): string => c.aiSummary?.summary?.next_actions[0]?.action ?? '';
export const caseNextActionColumn = col('nextAction', 'AI Next Action', caseNextAction);

/** Issue #141: "Category > Subcategory", for filtering and trend reports. */
export const caseCategory = (c: SupportCase): string => (c.category ? `${c.category} > ${c.subcategory ?? ''}` : '');

export const caseCategoryColumn = col('category', 'Category', caseCategory);

/**
 * How urgent a case is, 1 (most) to 5, from SAMSync's "P1" or ServiceNow's "1 - Critical" style labels.
 * 9 when the label is unknown, so those sort last.
 */
export const casePriorityRank = (priority: string | null | undefined): number => {
  const value = (priority ?? '').trim();
  const digit = /^p?\s*([1-5])\b/i.exec(value);
  if (digit) return Number(digit[1]);
  if (/critical|urgent/i.test(value)) return 1;
  if (/high/i.test(value)) return 2;
  if (/medium|moderate/i.test(value)) return 3;
  if (/low/i.test(value)) return 4;
  if (/planning/i.test(value)) return 5;
  return 9;
};

/** Badge colour for a priority: red for 1, amber for 2, grey for the rest. */
export const casePriorityTone = (priority: string | null | undefined): 'red' | 'amber' | 'gray' => {
  const rank = casePriorityRank(priority);
  return rank === 1 ? 'red' : rank === 2 ? 'amber' : 'gray';
};

const RAISED_VIA: Record<string, string> = {
  SAMSync: 'Sync',
  ORBIT: 'ORBIT',
  ServiceNowCustomer: 'ServiceNow: customer',
  ServiceNowTeam: 'ServiceNow: our team',
  Vendor: 'Vendor',
};

/** Issue #439: "Raised via". A vendor case is Vendor whoever recorded it, as on the server (CaseOrigin.Shown). */
export const caseRaisedVia = (c: SupportCase): string => (c.isVendorCase ? 'Vendor' : (RAISED_VIA[c.raisedVia ?? ''] ?? 'Unknown'));

export const caseRaisedViaColumn = col('raisedVia', 'Raised Via', caseRaisedVia);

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
  caseRaisedViaColumn,
  caseCategoryColumn,
  caseNextActionColumn,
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
  caseRaisedViaColumn,
  caseNextActionColumn,
  caseCreatedColumn,
  caseUpdatedColumn,
];
