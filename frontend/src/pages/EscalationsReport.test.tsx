import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { EscalationsReport } from './EscalationsReport';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead' }) }));
vi.mock('../api/client', () => ({
  apiJson: vi.fn().mockResolvedValue({
    thresholds: { caseStaleDays: 14, hotNoteDays: 14, escalateAfterDays: 7 },
    items: [
      { kind: 'Case', id: 'c1', accountName: 'Contoso', title: 'CS001 Agent down', priority: 'P2', source: 'ServiceNow',
        ownerName: 'Sam Lee', lastUpdate: '2026-01-01T00:00:00Z', idleDays: 30, link: '/cases/c1', state: 'Escalated to Leads' },
      { kind: 'HOT customer', id: 'a1', accountName: 'Fabrikam', title: 'No note on this HOT customer', priority: null, source: 'SAMSync',
        ownerName: 'Sam Lee', lastUpdate: '2026-01-01T00:00:00Z', idleDays: 20, link: '/accounts/a1', state: 'Owner told' },
    ],
  }),
}));

describe('EscalationsReport', () => {
  it('lists each escalation with its owner and a link to the case', async () => {
    const container = document.createElement('div');
    const root = createRoot(container);
    await act(async () =>
      root.render(
        <MemoryRouter>
          <EscalationsReport />
        </MemoryRouter>
      )
    );
    expect(container.querySelector('a[href="/cases/c1"]')?.textContent).toBe('CS001 Agent down');
    expect(container.textContent).toContain('Sam Lee');
    expect(container.textContent).toContain('Escalated to Leads');
    // Saved as SAMSync, shown as Sync
    expect([...container.querySelectorAll('td')].map((td) => td.textContent)).toContain('Sync');
    expect(container.textContent).not.toContain('SAMSync');
    act(() => root.unmount());
  });
});
