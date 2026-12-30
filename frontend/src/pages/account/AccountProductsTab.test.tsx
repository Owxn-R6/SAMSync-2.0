import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { useTableControls } from '../../components/useTableControls';
import { productTree } from '../../data/productPlatforms';
import { AccountProduct } from '../../types';
import { AccountProductsTab } from './AccountProductsTab';
import { accountProductColumns } from './accountTables';
import { newProduct } from './newRecords';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const product = (productName: string, productSet: string, endedAt?: string): AccountProduct => ({
  ...newProduct({ id: 'a1', name: 'Acme' } as never, 'Annual'), id: productName, productName, productSet, endedAt,
});

/** [heading, ...product names] per section. */
const tree = (products: AccountProduct[], platforms: string[] = [], rows = products) =>
  productTree(rows, products, platforms).map((s) => [s.heading, ...s.products.map((p) => p.productName)]);

describe('productTree', () => {
  const itv = product('IT Visibility', 'Atlas');

  it('sorts products into Platform and its sub-groups, with the rest on their own', () => {
    const all = [
      product('Risk Monitor', 'All Snow'), product('Asana', 'SIM Connector'), product('Flexera One', 'Flexera One'),
      product('SPE', 'SPE'), product('Snow Inventory', 'Platform'), product('SaaS Module', 'Atlas'),
      product('Atlas licence', 'Snow Atlas'), product('SLM licence', 'Snow License Manager'), product('Mystery', 'New Thing'), itv,
    ];
    expect(tree(all, ['SLM', 'SPE'])).toEqual([
      ['Platform', 'IT Visibility'],
      ['Snow Atlas', 'SaaS Module', 'Atlas licence'],
      ['SLM', 'Snow Inventory', 'SLM licence'],
      ['SPE', 'SPE'],
      ['Flexera One', 'Flexera One'],
      ['Connectors', 'Asana'],
      [null, 'Risk Monitor', 'Mystery'],
    ]);
    expect(productTree(all, all, []).flatMap((s) => s.products).map((p) => p.id).sort()).toEqual(all.map((p) => p.id).sort());
  });

  it('puts the Platform set under SPE for a customer on SPE and not SLM', () => {
    expect(tree([product('Snow License Manager', 'Platform')], ['SPE'])).toEqual([['Platform'], ['SPE', 'Snow License Manager']]);
  });

  it('keeps IT Visibility on its own without a live Platform product', () => {
    expect(tree([itv])).toEqual([[null, 'IT Visibility']]);
    expect(tree([itv, product('Old', 'Snow Atlas', '2026-01-01T00:00:00Z'), product('DEX', 'DEX')])).toEqual([
      ['Platform'], ['Snow Atlas', 'Old'], [null, 'IT Visibility', 'DEX'],
    ]);
  });

  it('does not move IT Visibility when a filter hides the rest', () => {
    expect(tree([itv, product('Asana', 'SIM Connector')], [], [itv])).toEqual([['Platform', 'IT Visibility']]);
  });
});

describe('AccountProductsTab', () => {
  let container: HTMLDivElement;
  let root: Root;
  const products = [
    product('Zoom', 'Atlas Connector'), product('Asana', 'SIM Connector'), product('SaaS Module', 'Atlas'),
    product('SAM Intelligence', 'Snow'),
  ];
  const columns = accountProductColumns([]);
  const onEnd = vi.fn();

  function Tab() {
    const table = useTableControls(products, columns);
    return <AccountProductsTab table={table} products={products} platforms={['Snow Atlas']} renewals={[]} canWrite onNew={() => {}} onEnd={onEnd} />;
  }
  const bodies = () => [...container.querySelectorAll('tbody')].map((b) =>
    [...b.querySelectorAll('th[scope="rowgroup"], td:first-child')].map((c) => c.firstChild?.textContent));

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => root.render(<Tab />));
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows one tbody per group, sorts inside the group and keeps the End button', () => {
    expect(bodies()).toEqual([['Platform'], ['Snow Atlas', 'SaaS Module'], ['Connectors', 'Zoom', 'Asana'], ['SAM Intelligence']]);
    act(() => container.querySelector<HTMLButtonElement>('th .th-sort')!.click());
    expect(bodies()).toEqual([['Platform'], ['Snow Atlas', 'SaaS Module'], ['Connectors', 'Asana', 'Zoom'], ['SAM Intelligence']]);
    act(() => [...container.querySelectorAll('button')].find((b) => b.textContent === 'End')!.click());
    expect(onEnd).toHaveBeenCalledWith(products[3]);
  });
});
