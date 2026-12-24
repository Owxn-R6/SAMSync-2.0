import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin', can: () => true }) }));
vi.mock('../api/client', () => ({
  apiJson: () =>
    Promise.resolve({
      total: 1,
      checks: [
        { key: 'a', label: 'Accounts with no renewal', fix: 'Add its renewal.', count: 1, items: [{ id: 'a1', name: 'Contoso', link: '/accounts/a1' }] },
        { key: 'b', label: 'Contacts with no email', fix: 'Add the email.', count: 0, items: [] },
      ],
    }),
}));

const { DataQualityPage } = await import('./DataQualityPage');

describe('DataQualityPage', () => {
  it('shows each check with its count and a link to fix each record', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter>
          <DataQualityPage />
        </MemoryRouter>
      )
    );

    // Checks with nothing to fix are grouped on one collapsed line
    expect([...container.querySelectorAll('summary')].map((s) => s.textContent)).toEqual([
      'Accounts with no renewal 1',
      'No issues (1)',
    ]);
    expect(container.querySelector('li')!.textContent).toBe('Contacts with no email');
    expect(container.querySelector('a[href="/accounts/a1"]')).not.toBeNull();
    expect(container.textContent).toContain('1 issue found.');
    expect(container.textContent).toContain('How to fix: Add its renewal.');
    expect(container.textContent).not.toContain('Add the email.');
    act(() => root.unmount());
  });
});
