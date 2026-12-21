// The fixed choices for the account screen's dropdowns.
// KEEP IN STEP with backend/SamSync.Api/Models/AccountFieldOptions.cs, which rejects anything else.

export const PLATFORMS = ['Snow Atlas', 'SPE', 'SLM', 'Flexera One', 'Xensam'] as const;

/** Only these platforms have a location. For every other platform the box is disabled and left empty. */
export const PLATFORM_LOCATIONS: Readonly<Record<string, readonly string[]>> = {
  'Snow Atlas': ['UK South', 'West Europe'],
  SLM: ['Local', 'Dedicated'],
  SPE: ['2', '3', '4', '5'],
};

export const MANAGED_SERVICE_TYPES = ['QBR', 'Tier 1', 'Tier 2'] as const;

export const HOT_LEVELS = ['Green', 'Amber', 'Red'] as const;

export const BILLING_SCHEDULES = ['1 Year', '3 Years'] as const;

export function locationsFor(platform: string | undefined): readonly string[] {
  return (platform && PLATFORM_LOCATIONS[platform]) || [];
}

/** Keeps the location if it still fits the platform, otherwise clears it. */
export function locationAfterPlatformChange(platform: string, location: string): string {
  return locationsFor(platform).includes(location) ? location : '';
}

export interface SelectOption {
  value: string;
  label: string;
}

/**
 * The options for a select. A value saved before the field became a dropdown is kept as an
 * extra option, marked as no longer used, so opening the account doesn't silently change it.
 */
export function selectOptions(
  options: readonly string[],
  current: string | undefined | null,
  marker = 'no longer used'
): SelectOption[] {
  const list = options.map((o) => ({ value: o, label: o }));
  if (current && !options.includes(current)) {
    list.push({ value: current, label: `${current} (${marker})` });
  }
  return list;
}

/** Badge colour class for a HOT escalation level (Red / Amber / Green). No level, or an older one, shows red. */
export function hotLevelBadgeClass(level: string | undefined | null): string {
  switch (level) {
    case 'Green':
      return 'badge-green';
    case 'Amber':
      return 'badge-amber';
    case 'Red':
      return 'badge-red';
    default:
      return 'badge-red';
  }
}

/** A product from GET /api/account-products/catalog (backend ProductCatalog.cs). */
export interface CatalogProduct {
  productName: string;
  productSet: string;
  productVendor: string;
}

/** Groups the catalogue by product set, keeping the catalogue's order, for <optgroup>s. */
export function groupCatalogBySet(catalog: readonly CatalogProduct[]): [string, CatalogProduct[]][] {
  const groups = new Map<string, CatalogProduct[]>();
  for (const p of catalog) {
    const list = groups.get(p.productSet) ?? [];
    list.push(p);
    groups.set(p.productSet, list);
  }
  return [...groups.entries()];
}

/** The people lists behind SAM Support, Analyst Aligned, L3 Escalation and ITXM Specialist (as in SAMSync 1.x). */
export type PeopleListKey = 'intelligence-analysts' | 'itxm-specialists';

export const PEOPLE_LISTS: readonly { key: PeopleListKey; title: string; usedFor: string }[] = [
  { key: 'intelligence-analysts', title: 'Intelligence Analyst', usedFor: 'SAM Support, Analyst Aligned and L3 Escalation' },
  { key: 'itxm-specialists', title: 'ITXM Specialist', usedFor: 'ITXM Specialist' },
];
