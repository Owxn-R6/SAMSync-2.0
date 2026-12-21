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
const data = { cases: [supportCase('CS-OPEN', true), supportCase('CS-CLOSED', false)] };
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => data }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ user: { id: 'u1' } }) }));

const { CasesPage } = await import('./CasesPage');

describe('CasesPage', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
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

  const shown = () => [...container.querySelectorAll('tbody a')].map((a) => a.textContent);

  it('hides closed cases until Show closed cases is ticked', () => {
    expect(shown()).toEqual(['CS-OPEN']);
    act(() => (container.querySelector('#show-closed-cases') as HTMLInputElement).click());
    expect(shown()).toEqual(expect.arrayContaining(['CS-OPEN', 'CS-CLOSED']));
  });
});
