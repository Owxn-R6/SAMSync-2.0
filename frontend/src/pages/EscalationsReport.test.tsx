import axe from 'axe-core';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiJson } from '../api/client';
import { chooseOption } from '../components/chooseOption';
import { EscalationsReport } from './EscalationsReport';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead' }) }));
vi.mock('../api/client', () => ({ apiJson: vi.fn() }));

const row = { accountName: 'Contoso', priority: '1 - Critical', isHot: false, ownerName: 'Sam Lee', lastResponse: '2026-12-01T09:00:00Z',
  journalRead: true, hoursQuiet: 6.25, limitHours: 4 };
const data = {
  thresholds: { p1Hours: 4, p2Hours: 8.5, p3Hours: 25.5, p4Hours: 25.5 },
  items: [
    { ...row, id: 'c1', link: '/cases/c1', title: 'CS001 Agent down', source: 'ServiceNow', state: 'Escalated to Leads' },
    { ...row, id: 'c2', link: '/cases/c2', title: 'CS002 Upload failing', source: 'SAMSync', isHot: true, limitHours: 2, slaPolicy: 'Gold', state: 'Acknowledged',
      acknowledgedBy: 'Alex Kim', acknowledgementNote: 'Chasing the engineer' },
  ],
};

const ackButton = (c: HTMLElement) => [...c.querySelectorAll('button')].find((b) => b.textContent === 'Acknowledge')!;

const render = async () => {
  // Attached, so a form submits
  const container = document.body.appendChild(document.createElement('div'));
  const root = createRoot(container);
  await act(async () =>
    root.render(
      <MemoryRouter>
        <EscalationsReport />
      </MemoryRouter>
    )
  );
  return { container, root };
};

describe('EscalationsReport', () => {
  beforeEach(() => vi.mocked(apiJson).mockReset().mockResolvedValue(data));

  it('lists each escalated case with its owner, limit and acknowledgement', async () => {
    const { container, root } = await render();
    expect(container.querySelector('a[href="/cases/c1"]')?.textContent).toBe('CS001 Agent down');
    expect(container.textContent).toContain('P1 4, P2 8.5, P3 25.5, P4 25.5');
    expect(container.textContent).toContain('6.3 of 4');
    // Issue #547: a contract's SLA policy is named beside the limit it set
    expect(container.textContent).toContain('(Gold SLA)');
    expect(container.textContent).toContain('1 - Critical (HOT)');
    expect(container.textContent).toContain('Acknowledged by Alex Kim: Chasing the engineer');
    // Saved as SAMSync, shown as Sync
    expect([...container.querySelectorAll('td')].map((td) => td.textContent)).toContain('Sync');
    expect(container.textContent).not.toContain('SAMSync');
    // Only the unacknowledged case can be acknowledged
    expect([...container.querySelectorAll('button')].filter((b) => b.textContent === 'Acknowledge')).toHaveLength(1);
    act(() => root.unmount());
    container.remove();
  });

  it('acknowledges with a note, then reloads the list', async () => {
    const { container, root } = await render();
    await act(async () => ackButton(container).click());
    const box = container.querySelector<HTMLTextAreaElement>('textarea')!;
    await act(async () => {
      const set = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!;
      set.call(box, 'On it');
      box.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => container.querySelector<HTMLButtonElement>('button[type="submit"]')!.click());
    expect(apiJson).toHaveBeenCalledWith('/reports/escalations/c1/acknowledge', 'Lead', { method: 'POST', body: { note: 'On it' } });
    expect(vi.mocked(apiJson).mock.calls.filter((c) => c[0] === '/reports/escalations')).toHaveLength(2);
    expect(container.querySelector('textarea')).toBeNull();
    act(() => root.unmount());
    container.remove();
  });

  it('shows why an acknowledgement failed', async () => {
    const { container, root } = await render();
    vi.mocked(apiJson).mockRejectedValueOnce(new Error('Already acknowledged by Alex Kim.'));
    await act(async () => ackButton(container).click());
    const box = container.querySelector<HTMLTextAreaElement>('textarea')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box, 'x');
      box.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => container.querySelector<HTMLButtonElement>('button[type="submit"]')!.click());
    expect(container.querySelector('[role="alert"]')?.textContent).toBe('Already acknowledged by Alex Kim.');
    act(() => root.unmount());
    container.remove();
  });

  it('separates summary, filters, and results, supports filtering/sorting, and passes axe', async () => {
    const { container, root } = await render();
    const summary = container.querySelector('section[aria-label="Escalations summary"]')!;
    const filters = container.querySelector('section[aria-label="Escalation filters"]')!;
    const details = container.querySelector('section[aria-label="Escalated cases"]')!;

    expect(summary).not.toBeNull();
    expect(filters).not.toBeNull();
    expect(details).not.toBeNull();
    expect([...summary.querySelectorAll('.kpi-card')].map((el) => el.textContent)).toEqual([
      'Escalated cases2 — show them',
      'Needs acknowledgement1 — show it',
      'Acknowledged1 — show it',
      'HOT customers1 — show it',
    ]);

    // Filter by state
    const state = filters.querySelector('input[aria-label="Filter by escalation state"]')!;
    await act(async () => chooseOption(state, 'Acknowledged'));
    expect(details.querySelectorAll('tbody tr')).toHaveLength(1);
    expect(details.querySelector('tbody tr')?.textContent).toContain('CS002 Upload failing');

    // Clear filters and verify sorting still works
    await act(async () => {
      ([...filters.querySelectorAll('button')].find((b) => b.textContent === 'Clear filters') as HTMLButtonElement).click();
    });
    expect(details.querySelectorAll('tbody tr')).toHaveLength(2);
    const sortCase = details.querySelector<HTMLButtonElement>('button[title="Sort by Case"]')!;
    await act(async () => sortCase.click());
    expect([...details.querySelectorAll('tbody tr td:nth-child(3)')].map((td) => td.textContent)).toEqual([
      'CS001 Agent down',
      'CS002 Upload failing',
    ]);

    const results = await axe.run(container, {
      runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' ')}`)).toEqual([]);
    act(() => root.unmount());
    container.remove();
  });

  it('filters the list to exactly what a summary number counted', async () => {
    const { container, root } = await render();
    for (const card of container.querySelectorAll<HTMLButtonElement>('button.kpi-card')) {
      await act(async () => card.click());
      const listed = container.querySelectorAll('tbody a').length;
      expect(card.textContent).toMatch(new RegExp(`${listed} — show (it|them)$`));
      expect(card.querySelector('.kpi-value')!.textContent).toBe(String(listed));
    }
    act(() => root.unmount());
    container.remove();
  });
});
