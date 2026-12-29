import { Account } from '../types';

/** The platforms a product set belongs to. Empty means unknown: listed under "Other" and never filtered out. */
export function productPlatform(productSet: string): readonly string[] {
  if (['Atlas', 'Atlas Connector', 'SIM Connector', 'Connector'].includes(productSet)) return ['Snow Atlas'];
  if (['Snow', 'All Snow'].includes(productSet)) return ['Snow Atlas', 'SLM', 'SPE'];
  if (/^SLM\b/.test(productSet)) return ['SLM'];
  if (/^SPE\b/.test(productSet)) return ['SPE'];
  if (productSet === 'Xensam') return ['Xensam'];
  if (productSet === 'DEX') return ['Dex'];
  if (productSet === 'Zluri') return ['Zluri'];
  return [];
}

/** The one place that says which platforms a customer runs. */
export function customerPlatforms(account: Pick<Account, 'platform'>): string[] {
  return account.platform ? [account.platform] : [];
}
