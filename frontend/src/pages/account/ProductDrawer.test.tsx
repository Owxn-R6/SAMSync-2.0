import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { customerPlatforms, productPlatform } from '../../data/productPlatforms';
import { AccountProduct } from '../../types';
import { newProduct } from './newRecords';
import { ProductDrawer } from './ProductDrawer';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const catalog = [
  { productName: 'SaaS Module', productSet: 'Atlas', productVendor: 'Flexera' },
  { productName: 'IT Visibility', productSet: 'Atlas', productVendor: 'Flexera' },
  { productName: 'Aternity', productSet: 'DEX', productVendor: 'Riverbed' },
  { productName: 'Mystery', productSet: 'New Thing', productVendor: 'Acme' },
];

describe('ProductDrawer picker', () => {
  let container: HTMLDivElement;
  let root: Root;
  const field = () => container.querySelector<HTMLInputElement>('input[role="combobox"]')!;
  const options = () => [...container.querySelectorAll('[role="option"]:not([data-value=""])')].map((o) => o.textContent);
  const headings = () => [...container.querySelectorAll('.combobox-group')].map((o) => o.textContent);
  const active = () => document.getElementById(field().getAttribute('aria-activedescendant') ?? '')?.textContent;
  const open = () => act(() => field().click());
  const key = (k: string) => act(() => field().dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true })));
  const type = (text: string) =>
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(field(), text);
      field().dispatchEvent(new Event('input', { bubbles: true }));
    });

  function Drawer({ platforms, added }: { platforms: string[]; added: string[] }) {
    const [product, setProduct] = useState<AccountProduct>(newProduct({ id: 'a1', name: 'Acme' } as never, 'Annual'));
    return (
      <ProductDrawer product={product} onChange={setProduct} catalog={catalog} catalogError=""
        platforms={platforms} addedNames={added} onSubmit={() => {}} onClose={() => {}} />
    );
  }
  const show = (platforms: string[] = [], added: string[] = []) => {
    act(() => root.render(<Drawer platforms={platforms} added={added} />));
    open();
  };

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('searches name, set and vendor', () => {
    show();
    type('visib');
    expect(options()).toEqual(['IT Visibility']);
    type('dex');
    expect(options()).toEqual(['Aternity']);
    type('flexera');
    expect(options()).toEqual(['SaaS Module', 'IT Visibility']);
  });

  it('groups by set with a count, and unknown sets under Other', () => {
    show();
    expect(headings()).toEqual(['Atlas (2)', 'DEX (1)', 'Other (1)']);
    expect(container.querySelector('input[type="checkbox"]')).toBeNull();
    const option = container.querySelector('[data-value="IT Visibility"]')!;
    expect(document.getElementById(option.getAttribute('aria-describedby')!)!.textContent).toBe('Atlas (2)');
  });

  it("shows the customer's platform first, keeps unknown sets, and Show all shows the rest", () => {
    show(['Dex']);
    expect(headings()).toEqual(['DEX (1)', 'Other (1)']);
    act(() => container.querySelector<HTMLInputElement>('input[type="checkbox"]')!.click());
    open();
    expect(options()).toEqual(['SaaS Module', 'IT Visibility', 'Aternity', 'Mystery']);
  });

  it('offers IT Visibility to a Flexera One customer', () => {
    show(['Flexera One']);
    expect(options()).toEqual(['IT Visibility', 'Mystery']);
  });

  it('shows everything when nothing in the catalogue is for the platform', () => {
    show(['Zluri']);
    expect(options()).toHaveLength(4);
  });

  it('disables products already added and keeps the keyboard off them', () => {
    show([], ['SaaS Module']);
    const first = container.querySelector('[data-value="SaaS Module"]')!;
    expect(first.textContent).toBe('SaaS Module (Already added)');
    expect(first.getAttribute('aria-disabled')).toBe('true');
    type('flexera');
    expect(active()).toBe('IT Visibility');
    key('ArrowUp');
    expect(active()).toBe('IT Visibility');
    key('Enter');
    expect(field().value).toBe('IT Visibility');
  });

  it('maps sets to platforms and reads the customer platform', () => {
    expect(productPlatform('All Snow')).toEqual(['Snow Atlas', 'SLM', 'SPE']);
    expect(productPlatform('SIM Connector')).toEqual(['Snow Atlas', 'SLM', 'SPE']);
    expect(productPlatform('Atlas Connector')).toEqual(['Snow Atlas']);
    expect(productPlatform('Platform')).toEqual(['SLM', 'SPE']);
    expect(productPlatform('Flexera One')).toEqual(['Flexera One']);
    expect(productPlatform('Unheard of')).toEqual([]);
    expect(customerPlatforms({ platform: 'SPE' })).toEqual(['SPE']);
    expect(customerPlatforms({ platform: '' })).toEqual([]);
  });
});
