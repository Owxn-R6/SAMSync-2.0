import { describe, expect, it } from 'vitest';
import {
  groupCatalogBySet,
  hotLevelBadgeClass,
  locationAfterPlatformChange,
  locationsFor,
  selectOptions,
} from './accountFieldOptions';

describe('account dropdown options', () => {
  it('gives Snow Atlas, SLM and SPE their own locations and nothing for other platforms', () => {
    expect(locationsFor('Snow Atlas')).toEqual(['UK South', 'West Europe']);
    expect(locationsFor('SLM')).toEqual(['Local', 'Dedicated']);
    expect(locationsFor('SPE')).toEqual(['2', '3', '4', '5']);
    expect(locationsFor('Flexera One')).toEqual([]);
    expect(locationsFor('Xensam')).toEqual([]);
    expect(locationsFor('')).toEqual([]);
  });

  it('clears the location when it no longer fits the new platform', () => {
    expect(locationAfterPlatformChange('SLM', 'UK South')).toBe('');
    expect(locationAfterPlatformChange('Xensam', 'Local')).toBe('');
    expect(locationAfterPlatformChange('Snow Atlas', 'West Europe')).toBe('West Europe');
  });

  it('keeps an older saved value as a marked extra option', () => {
    expect(selectOptions(['Green', 'Orange', 'Red'], 'Priority Escalation')).toEqual([
      { value: 'Green', label: 'Green' },
      { value: 'Orange', label: 'Orange' },
      { value: 'Red', label: 'Red' },
      { value: 'Priority Escalation', label: 'Priority Escalation (no longer used)' },
    ]);
    expect(selectOptions(['Green', 'Orange', 'Red'], 'Red')).toHaveLength(3);
    expect(selectOptions(['Green'], undefined)).toHaveLength(1);
    expect(selectOptions(['Ann'], 'Bob', 'not on the list')[1].label).toBe('Bob (not on the list)');
  });

  it('colour codes the HOT level', () => {
    expect(hotLevelBadgeClass('Green')).toBe('badge-green');
    expect(hotLevelBadgeClass('Amber')).toBe('badge-amber');
    expect(hotLevelBadgeClass('Red')).toBe('badge-red');
    expect(hotLevelBadgeClass('Something old')).toBe('badge-red');
    expect(hotLevelBadgeClass(undefined)).toBe('badge-red');
  });
});

describe('product catalogue grouping', () => {
  it('groups products by set in catalogue order', () => {
    const groups = groupCatalogBySet([
      { productName: 'Box (Atlas Connector)', productSet: 'Atlas Connector', productVendor: 'Flexera' },
      { productName: 'Asana', productSet: 'SIM Connector', productVendor: 'Flexera' },
      { productName: 'Zoom', productSet: 'Atlas Connector', productVendor: 'Flexera' },
    ]);
    expect(groups.map(([set, items]) => [set, items.map((i) => i.productName)])).toEqual([
      ['Atlas Connector', ['Box (Atlas Connector)', 'Zoom']],
      ['SIM Connector', ['Asana']],
    ]);
  });
});
