import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const supportCase = (id: string, isActive: boolean) => ({
  id,
  caseNumber: id,
  accountName: 'Contoso',
  shortDescription: `Case ${id}`,
  contactName: '',
  assignedUser: 'Sam',
  state: isActive ? 'Open' : 'Closed',
  priority: 'P2',
  isActive,
  openedAt: '2026-12-01T00:00:00Z',
});
const data = {
  loadClosedCases: vi.fn(async () => {}),
  allCasesLoaded: false,
  cases: [
    { ...supportCase('CS-OPEN', true), caseSource: 'ServiceNow', accountId: 'a1' },
    supportCase('CS-CLOSED', false),
    // A ServiceNow case whose customer isn't mapped yet
    { ...supportCase('CS-UNMAPPED', true), caseSource: 'ServiceNow', accountId: '', accountName: '' },
  ],
};
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ user: { id: 'u1' }, can: () => false }) }));

const { CasesPage } = await import('./CasesPage');

describe('CasesPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    data.loadClosedCases.mockClear();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() =>
      root.render(
        <MemoryRouter>
          <CasesPage />
        </MemoryRouter>
      )
    );
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  // The main table is the first; the Not mapped section has its own
  const shown = () => [...container.querySelector('.data-table')!.querySelectorAll('tbody a')].map((a) => a.textContent);
  const notMapped = () => [...container.querySelectorAll('.not-mapped-cases tbody a')].map((a) => a.textContent);

  it('hides closed cases until Show closed cases is ticked', () => {
    expect(shown()).toEqual(['CS-OPEN']);
    act(() => (container.querySelector('#show-closed-cases') as HTMLInputElement).click());
    expect(shown()).toEqual(expect.arrayContaining(['CS-OPEN', 'CS-CLOSED']));
  });

  it('fetches the older closed cases only once Show closed cases is ticked', () => {
    expect(data.loadClosedCases).not.toHaveBeenCalled();
    act(() => (container.querySelector('#show-closed-cases') as HTMLInputElement).click());
    expect(data.loadClosedCases).toHaveBeenCalledTimes(1);
  });

  it('files ServiceNow cases with no mapped customer under Not mapped', () => {
    expect(shown()).not.toContain('CS-UNMAPPED');
    expect(notMapped()).toEqual(['CS-UNMAPPED']);
    expect(container.querySelector('.not-mapped-cases summary')?.textContent).toContain('Not mapped (1)');
  });

  it('sums hidden closed cases into one row that shows them when clicked', () => {
    const row = container.querySelector('.data-table .closed-cases-row button') as HTMLButtonElement;
    expect(row.textContent).toBe('1 recently closed case: click to show all closed');
    act(() => row.click());
    expect(shown()).toEqual(expect.arrayContaining(['CS-OPEN', 'CS-CLOSED']));
    expect(container.querySelector('.data-table .closed-cases-row')).toBeNull();
  });
});
