import type { Account, AccountContact, AccountRenewal } from '../types';
import { localDate } from '../utils/localDate';

/** Issue #556. KEEP IN STEP with AccountHierarchy.MaxAccountDepth in backend/SamSync.Api/Data/AccountHierarchy.cs. */
export const MAX_ACCOUNT_DEPTH = 5;

interface Node {
  id: string;
  parent: string;
}

const accountNode = (a: Account): Node => ({ id: a.id, parent: a.parentAccountId ?? '' });
const contactNode = (c: AccountContact): Node => ({ id: c.id, parent: c.reportsToContactId ?? '' });

/** The record's ancestors, top first. Stops at a missing record or a loop. */
function chain(nodes: Node[], id: string): string[] {
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const out: string[] = [];
  for (let p = byId.get(id)?.parent ?? ''; p && byId.has(p) && !out.includes(p) && p !== id; p = byId.get(p)?.parent ?? '') out.unshift(p);
  return out;
}

/** Everything below the record, nearest first. */
function below(nodes: Node[], id: string): string[] {
  const out: string[] = [];
  for (let level = [id]; level.length > 0; ) {
    level = nodes.filter((n) => level.includes(n.parent) && n.id !== id && !out.includes(n.id)).map((n) => n.id);
    out.push(...level);
  }
  return out;
}

/** Levels from the record down to its deepest descendant, the record included. */
function height(nodes: Node[], id: string): number {
  let h = 1;
  for (let level = [id], seen = new Set([id]); ; h++) {
    level = nodes.filter((n) => level.includes(n.parent) && !seen.has(n.id)).map((n) => n.id);
    level.forEach((x) => seen.add(x));
    if (level.length === 0) return h;
  }
}

export const accountAncestors = (accounts: Account[], id: string): Account[] =>
  chain(accounts.map(accountNode), id).map((x) => accounts.find((a) => a.id === x)!);

export const accountDescendants = (accounts: Account[], id: string): Account[] =>
  below(accounts.map(accountNode), id).map((x) => accounts.find((a) => a.id === x)!);

/** The accounts the API would accept as this account's parent: no loop and at most MAX_ACCOUNT_DEPTH levels. */
export function parentChoices(accounts: Account[], id: string): Account[] {
  const nodes = accounts.map(accountNode);
  const under = new Set(below(nodes, id));
  const myHeight = height(nodes, id);
  return accounts.filter((a) => a.id !== id && !under.has(a.id) && chain(nodes, a.id).length + 1 + myHeight <= MAX_ACCOUNT_DEPTH);
}

/** The contacts this one can report to: the same account's, not themselves or anyone who already reports to them. */
export function reportsToChoices(contacts: AccountContact[], contact: AccountContact): AccountContact[] {
  const mine = contacts.filter((c) => c.accountId === contact.accountId);
  const under = new Set(below(mine.map(contactNode), contact.id));
  return mine.filter((c) => c.id !== contact.id && !under.has(c.id));
}

export interface OrgNode {
  contact: AccountContact;
  reports: OrgNode[];
}

/** One account's contacts as an org chart: people with no manager (or one no longer listed) at the top. */
export function orgTree(contacts: AccountContact[]): OrgNode[] {
  const ids = new Set(contacts.map((c) => c.id));
  const build = (c: AccountContact, seen: Set<string>): OrgNode => ({
    contact: c,
    reports: contacts.filter((r) => r.reportsToContactId === c.id && !seen.has(r.id)).map((r) => build(r, new Set([...seen, r.id]))),
  });
  return contacts.filter((c) => !c.reportsToContactId || !ids.has(c.reportsToContactId)).map((c) => build(c, new Set([c.id])));
}

export const RENEWAL_WINDOW_DAYS = 90;

/** Live renewals of these accounts ending between today and RENEWAL_WINDOW_DAYS from now. */
export function renewalsDue(renewals: AccountRenewal[], accountIds: string[]): number {
  const today = localDate();
  const until = localDate(new Date(Date.now() + RENEWAL_WINDOW_DAYS * 86_400_000));
  return renewals.filter((r) => accountIds.includes(r.accountId) && !r.expired && r.endDate >= today && r.endDate <= until).length;
}
