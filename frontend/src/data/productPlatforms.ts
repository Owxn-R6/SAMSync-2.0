import { allPlatforms } from './accountFieldOptions';

/** The managed service (db/163). KEEP IN STEP with ProductCatalog.SamIntelligence. */
export const SAM_INTELLIGENCE = 'SAM Intelligence';

/** The platforms a product set belongs to. Empty means unknown: listed under "Other" and never filtered out. */
export function productPlatform(productSet: string): readonly string[] {
  if (['Atlas', 'Atlas Connector'].includes(productSet)) return ['Snow Atlas'];
  // Integration Manager (SIM) connectors feed SLM/SPE and Snow Atlas alike
  if (['Snow', 'All Snow', 'SIM Connector', 'Connector'].includes(productSet)) return ['Snow Atlas', 'SLM', 'SPE'];
  // The primary product: these platforms are its sub-products
  if (productSet === 'Platform') return ['Snow Atlas', 'SLM', 'SPE', 'Flexera One'];
  if (/^SLM\b/.test(productSet)) return ['SLM'];
  if (/^SPE\b/.test(productSet)) return ['SPE'];
  if (productSet === 'Xensam') return ['Xensam'];
  if (productSet === 'DEX') return ['Dex'];
  if (productSet === 'Zluri') return ['Zluri'];
  return [];
}

/** The one place that says which platforms a customer runs, the main one first. */
export function customerPlatforms(account: Parameters<typeof allPlatforms>[0]): string[] {
  return [...new Set(allPlatforms(account).map((p) => p.platform))];
}
