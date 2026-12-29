import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chooseOption } from '../components/chooseOption';
import { forgetListState } from '../hooks/useListState';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const product = (productName: string) => ({
  vendor: 'Contoso', productSlug: productName, productName, version: '1.0', releaseDate: '2026-01-01', checkedAt: '2026-12-20T10:00:00Z',
});
const data = { status: 'ok', products: [product('Alpha'), product('Beta')] };
vi.mock('../api/client', () => ({ apiJson: async () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', authStatus: 'ready' }) }));

const { ProductReleasesPage } = await import('./ProductReleasesPage');

describe('ProductReleasesPage list state', () => {
  let container: HTMLDivElement;
  let root: Root;
  const open = async () => {
    container = document.createElement('div');
    root = createRoot(container);
    await act(async () => root.render(<MemoryRouter><ProductReleasesPage /></MemoryRouter>));
  };
  const names = () => [...container.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
  const sortByProduct = () => container.querySelector<HTMLButtonElement>('button[title="Sort by Product"]')!;

  beforeEach(() => {
    forgetListState();
    window.localStorage.clear();
  });
  afterEach(() => act(() => root.unmount()));

  it('remembers the sort', async () => {
    await open();
    act(() => sortByProduct().click());
    act(() => sortByProduct().click());
    expect(names()).toEqual(['Beta', 'Alpha']);
    act(() => root.unmount());
    await open();
    expect(names()).toEqual(['Beta', 'Alpha']);
  });

  it('restores a saved view', async () => {
    window.localStorage.setItem('samsync_saved_views:local:releases',
      JSON.stringify([{ name: 'Beta only', state: { search: 'beta', columns: {}, sort: null } }]));
    await open();
    act(() => chooseOption(container.querySelector('input[aria-label="Saved views"]')!, 'Beta only'));
    expect(names()).toEqual(['Beta']);
  });

  it('opens the versions a product counted', async () => {
    await open();
    const link = container.querySelector('a[aria-label="1 versions of Alpha — show it"]')!;
    expect(link.getAttribute('href')).toBe('/releases/Alpha');
    expect(link.textContent).toBe('1');
  });
});
