import { AccountOption } from '../types';

// Automatic raising (db/069): what an admin can choose, and the one sentence that says what the choices do

// KEEP IN STEP: ServiceNowAutoRaise.AllKinds in SharedEntities.cs. The key is the start of an ORBIT problem's key (TechHealth.cs)
export const KINDS: { key: string; label: string; short: string }[] = [
  { key: 'extender', label: 'Extenders that have stopped', short: 'stopped Extenders' },
  { key: 'extender-release', label: 'Extenders on an old release (always amber)', short: 'old Extender releases' },
  { key: 'connector', label: 'Connectors that are failing', short: 'failing connectors' },
  { key: 'agents', label: 'Snow agents that are old or out of support', short: 'old Snow agents' },
  { key: 'coverage', label: 'Too few devices reporting', short: 'too few devices reporting' },
  { key: 'arriving', label: 'No new inventory scans', short: 'no new scans' },
];

export interface AutoRaiseChoices {
  allCustomers: boolean;
  accountIds: string[];
  includeAmber: boolean;
  kinds: string[];
  readingsBeforeRaising: number;
  maxPerCustomerPerDay: number;
  maxPerDay: number;
}

export interface AutoRaise extends AutoRaiseChoices {
  isOn: boolean;
  switchedOnAt: string | null;
  switchedOnBy: string | null;
  most: { readings: number; perCustomer: number; perDay: number };
}

// The choices alone, with customers no longer in the list left out and everything in one order, so two can be compared
export function choicesOf(s: AutoRaiseChoices, accounts: AccountOption[]): AutoRaiseChoices {
  return {
    allCustomers: s.allCustomers,
    accountIds: s.allCustomers ? [] : accounts.filter((a) => s.accountIds.includes(a.id)).map((a) => a.id),
    includeAmber: s.includeAmber,
    kinds: KINDS.filter((k) => s.kinds.includes(k.key)).map((k) => k.key),
    readingsBeforeRaising: s.readingsBeforeRaising,
    maxPerCustomerPerDay: s.maxPerCustomerPerDay,
    maxPerDay: s.maxPerDay,
  };
}

const list = (words: string[]) => (words.length < 2 ? words.join('') : `${words.slice(0, -1).join(', ')} and ${words[words.length - 1]}`);

function customersIn(c: AutoRaiseChoices, accounts: AccountOption[]): string {
  if (c.allCustomers) return 'any customer';
  const names = accounts.filter((a) => c.accountIds.includes(a.id)).map((a) => a.name);
  return names.length > 3 ? `any of ${names.length} chosen customers` : names.join(' or ');
}

export function summaryOf(s: AutoRaiseChoices, accounts: AccountOption[]): string {
  const c = choicesOf(s, accounts);
  if (c.kinds.length === 0) return 'Nothing would be raised: no kind of problem is chosen.';
  if (!c.allCustomers && c.accountIds.length === 0) return 'Nothing would be raised: no customer is chosen.';
  if (c.kinds.join() === 'extender-release' && !c.includeAmber) return 'Nothing would be raised: old Extender releases are always amber, and only red is chosen.';
  const kinds = c.kinds.length === KINDS.length ? '' : ` (${list(KINDS.filter((k) => c.kinds.includes(k.key)).map((k) => k.short))})`;
  const seen = c.readingsBeforeRaising > 1 ? `once ORBIT has seen it in ${c.readingsBeforeRaising} readings in a row` : 'the first time ORBIT sees it';
  return (
    `ORBIT raises a case for ${customersIn(c, accounts)} when a new ${c.includeAmber ? 'red or amber' : 'red'} problem shows up${kinds}, ${seen}. ` +
    `At most ${c.maxPerCustomerPerDay} a day for one customer and ${c.maxPerDay} a day in total.`
  );
}
