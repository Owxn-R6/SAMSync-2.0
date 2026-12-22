import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../context/SamSyncDataContext', () => ({
  useSamSyncData: () => ({
    accounts: [], projects: [], documents: [], cases: [],
    allCasesLoaded: true, loadClosedCases: async () => {},
  }),
}));

const { CommandPalette } = await import('./CommandPalette');

describe('CommandPalette', () => {
  it('focuses the search box when it opens', () => {
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    act(() => root.render(<MemoryRouter><CommandPalette open onClose={() => {}} /></MemoryRouter>));
    expect(document.activeElement).toBe(container.querySelector('.cmdk-input'));
    act(() => root.unmount());
    container.remove();
  });
});
