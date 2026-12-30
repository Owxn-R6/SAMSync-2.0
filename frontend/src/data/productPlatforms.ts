import type { AccountProduct } from '../types';
import { allPlatforms } from './accountFieldOptions';

/** The managed service (db/163). KEEP IN STEP with ProductCatalog.SamIntelligence. */
export const SAM_INTELLIGENCE = 'SAM Intelligence';

/** The platforms a product set belongs to. Empty means unknown: listed under "Other" and never filtered out. */
export function productPlatform(productSet: string): readonly string[] {
  if (['Atlas', 'Atlas Connector'].includes(productSet)) return ['Snow Atlas'];
  // Integration Manager (SIM) connectors feed SLM/SPE and Snow Atlas alike
  if (['Snow', 'All Snow', 'SIM Connector', 'Connector'].includes(productSet)) return ['Snow Atlas', 'SLM', 'SPE'];
  // Holds only Snow License Manager and Snow Inventory
  if (productSet === 'Platform') return ['SLM', 'SPE'];
  if (productSet === 'Flexera One') return ['Flexera One'];
  if (/^SLM\b/.test(productSet)) return ['SLM'];
  if (/^SPE\b/.test(productSet)) return ['SPE'];
  if (productSet === 'Xensam') return ['Xensam'];
  if (productSet === 'DEX') return ['Dex'];
  if (productSet === 'Zluri') return ['Zluri'];
  return [];
}

const IT_VISIBILITY = 'IT Visibility';

/** productPlatform, plus Flexera One for IT Visibility: its set is Atlas but it is sold on both. */
export function catalogPlatforms(p: { productName: string; productSet: string }): readonly string[] {
  const of = productPlatform(p.productSet);
  return p.productName === IT_VISIBILITY ? [...of, 'Flexera One'] : of;
}

const PLATFORM_GROUPS = ['Snow Atlas', 'SLM', 'SPE', 'Flexera One', 'Connectors'] as const;

/** The Platform sub-group a product set sits in; undefined is a product of its own. */
function platformGroup(productSet: string, platforms: readonly string[]): (typeof PLATFORM_GROUPS)[number] | undefined {
  if (/connector/i.test(productSet)) return 'Connectors';
  // 'Snow Atlas' and 'Snow License Manager' are the sets connector licences are added under
  if (productSet === 'Atlas' || productSet === 'Snow Atlas') return 'Snow Atlas';
  if (productSet === 'Platform' || productSet === 'Snow License Manager') return platforms.includes('SPE') && !platforms.includes('SLM') ? 'SPE' : 'SLM';
  if (/^SLM\b/.test(productSet)) return 'SLM';
  if (/^SPE\b/.test(productSet)) return 'SPE';
  if (productSet === 'Flexera One') return 'Flexera One';
  return undefined;
}

export interface ProductSection {
  /** Null for the products of their own. */
  heading: string | null;
  sub: boolean;
  products: AccountProduct[];
}

/**
 * Platform is the primary product and the groups under it are its sub-products. Display only.
 * `rows` are the products to show, in order; `all` is everything the customer has, so a filter never moves a product.
 */
export function productTree(rows: readonly AccountProduct[], all: readonly AccountProduct[], platforms: readonly string[]): ProductSection[] {
  const groupOf = (p: AccountProduct) => (p.productName === IT_VISIBILITY ? undefined : platformGroup(p.productSet, platforms));
  // IT Visibility sits under Platform only when there is a live Platform product to sit with
  const itvUnder = all.some((p) => !p.endedAt && groupOf(p));
  const direct = rows.filter((p) => p.productName === IT_VISIBILITY && itvUnder);
  const groups = PLATFORM_GROUPS.map((g) => ({ heading: g, sub: true, products: rows.filter((p) => groupOf(p) === g) }))
    .filter((s) => s.products.length);
  const own = rows.filter((p) => !groupOf(p) && !direct.includes(p));
  return [
    ...(direct.length || groups.length ? [{ heading: 'Platform', sub: false, products: direct }] : []),
    ...groups,
    ...(own.length ? [{ heading: null, sub: false, products: own }] : []),
  ];
}

/** The one place that says which platforms a customer runs, the main one first. */
export function customerPlatforms(account: Parameters<typeof allPlatforms>[0]): string[] {
  return [...new Set(allPlatforms(account).map((p) => p.platform))];
}
