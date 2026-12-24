import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LatestReleases } from '../types';
import { chooseOption, chosenValue, optionValues } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

let answer: Promise<LatestReleases>;
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant', authStatus: 'authenticated' }) }));
vi.mock('../api/client', () => ({ apiJson: () => answer }));

const { ApplicationVersionSelect } = await import('./ApplicationVersionSelect');

const releases: LatestReleases = {
  status: 'ok',
  pages: 2,
  pagesWithoutVersions: [],
  products: [
    {
      vendor: 'Flexera',
      productSlug: 'snow-inventory-agent-for-windows',
      productName: 'Snow Inventory Agent for Windows',
      version: '26.2.0',
      releaseDate: '2026-11-01',
      pageUrl: 'https://docs.flexera.com/x/',
      pageTitle: 'Snow Inventory Agent for Windows 26',
      checkedAt: '2026-12-17T10:00:00Z',
      versions: [
        { version: '26.2.0', releaseDate: '2026-11-01' },
        { version: '7.6.0', releaseDate: '2025-12-01' },
      ],
    },
  ],
};

describe('ApplicationVersionSelect', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
  });

  async function show(value: string) {
    const onChange = vi.fn();
    await act(async () => {
      root.render(<ApplicationVersionSelect value={value} onChange={onChange} />);
    });
    return onChange;
  }

  it('offers every synced version, grouped by product, and keeps a value that is not one of them', async () => {
    answer = Promise.resolve(releases);
    const onChange = await show('9.34.1');

    const select = container.querySelector('.combobox')!;
    expect(container.querySelector('.combobox-group')!.textContent).toBe('Snow Inventory Agent for Windows');
    expect(optionValues(select)).toEqual(['', '9.34.1', '26.2.0', '7.6.0']);
    expect(chosenValue(select)).toBe('9.34.1');

    await act(async () => chooseOption(select, '7.6.0'));
    expect(onChange).toHaveBeenCalledWith('7.6.0');
  });

  it('is a text box when no releases are synced', async () => {
    answer = Promise.resolve({ ...releases, products: [] });
    await show('9.34.1');

    expect(container.querySelector('select')).toBeNull();
    expect(container.querySelector('input')!.value).toBe('9.34.1');
  });
});
