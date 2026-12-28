import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { Outlet } from 'react-router-dom';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('./components/Layout', () => ({ Layout: () => <Outlet /> }));
vi.mock('./context/PageContentProvider', () => ({ PageContentProvider: ({ children }: { children: React.ReactNode }) => children }));
vi.mock('./context/SamSyncDataProvider', () => ({ SamSyncDataProvider: ({ children }: { children: React.ReactNode }) => children }));
vi.mock('./pages/TasksPage', () => ({ TasksPage: () => <h1>Consultancy Tasks</h1> }));

const { AuthenticatedApp } = await import('./AuthenticatedApp');

describe('old /tasks links', () => {
  it('open the Tasks tab on Consultancy', async () => {
    window.history.pushState({}, '', '/tasks');
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () => root.render(<AuthenticatedApp />));
    await vi.waitFor(() => expect(container.querySelector('h1')?.textContent).toBe('Consultancy Tasks'));
    expect(window.location.pathname + window.location.search).toBe('/consultancy?tab=tasks');
    expect(container.querySelector('[role="tab"][aria-selected="true"]')!.textContent).toBe('Tasks');
    act(() => root.unmount());
  });
});
