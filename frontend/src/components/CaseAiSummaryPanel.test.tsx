import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { SupportCase } from '../types';
import { caseNextAction } from '../data/caseColumns';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const apiJson = vi.fn().mockResolvedValue(undefined);
vi.mock('../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/client')>()),
  apiJson,
}));
vi.mock('../auth/RoleContext', () => ({
  useRole: () => ({ role: 'Analyst', authStatus: 'authenticated' }),
}));

const { CaseAiSummaryPanel } = await import('./CaseAiSummaryPanel');

const summary = {
  what_has_been_done: ['Raised with Flexera'],
  next_actions: [{ action: 'Chase Flexera for an update', priority: 'High' as const }],
  waiting_on: 'Vendor' as const,
  risk: { level: 'Medium' as const, reason: 'Open for two months' },
  key_facts: ['FNMS 2024 R1'],
};
const aCase = (aiSummary?: SupportCase['aiSummary']) =>
  ({ id: 'c-1', caseSource: 'ServiceNow', aiSummary }) as SupportCase;

const show = (c: SupportCase) => {
  const container = document.createElement('div');
  act(() => createRoot(container).render(<CaseAiSummaryPanel supportCase={c} />));
  return container;
};
const button = (container: HTMLElement) => container.querySelector('button')!;

describe('CaseAiSummaryPanel', () => {
  it('asks for a summary and shows it as queued', async () => {
    const container = show(aCase());
    expect(container.textContent).toContain('No summary yet.');
    expect(button(container).textContent).toContain('Summarise');

    await act(async () => button(container).click());

    expect(apiJson).toHaveBeenCalledWith('/cases/c-1/summary/refresh', 'Analyst', { method: 'POST' });
    expect(container.textContent).toContain('Queued');
    expect(button(container).disabled).toBe(true);
  });

  it('says why a queued summary is waiting once the daily AI limit is reached', async () => {
    apiJson.mockResolvedValueOnce({ message: 'AI paused until tomorrow (daily limit reached)' });
    const container = show(aCase({ status: 'Pending', stale: false, queued: true }));
    await act(async () => {});
    expect(container.textContent).toContain('AI paused until tomorrow (daily limit reached). The summary asked for will be made after that.');
    expect(container.textContent).not.toContain('within a few minutes');
    expect(button(container).disabled).toBe(true);
    expect(button(container).title).toContain('AI paused');
  });

  it('shows a ready summary, labelled as AI-generated', () => {
    const container = show(aCase({ status: 'Ready', stale: false, queued: false, summary }));
    expect(container.textContent).toContain('AI-generated from the ServiceNow notes: check before acting');
    expect(container.textContent).toContain('Chase Flexera for an update');
    expect(container.textContent).toContain('Open for two months');
    expect(button(container).textContent).toContain('Refresh');
    expect(button(container).disabled).toBe(false);
  });

  it('keeps the previous summary on screen when an update fails or it goes out of date', () => {
    const container = show(
      aCase({
        status: 'Failed',
        stale: true,
        queued: false,
        error: 'The AI service returned HTTP 500.',
        summary,
      })
    );
    for (const text of [
      'Out of date',
      'Last attempt failed',
      'The AI service returned HTTP 500.',
      'Raised with Flexera',
    ])
      expect(container.textContent).toContain(text);
  });

  it('gives the case tables the top next action', () => {
    expect(caseNextAction(aCase({ status: 'Ready', stale: false, queued: false, summary }))).toBe(
      'Chase Flexera for an update'
    );
    expect(caseNextAction(aCase())).toBe('');
  });
});
