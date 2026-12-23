import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { SamDocument } from '../../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const apiJson = vi.fn();
vi.mock('../../api/client', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../../api/client')>()),
  apiJson,
}));
let canWrite = true;
vi.mock('../../auth/RoleContext', () => ({
  useRole: () => ({ role: 'CJT', can: (p: string) => p === 'cases:write' && canWrite }),
}));

const { AdviceTab } = await import('./AdviceTab');
const { draftFor, isSaved } = await import('./adviceCase');

const SAVED = '11111111-2222-3333-4444-555555555555';
const OTHER = '66666666-7777-8888-9999-000000000000';
const doc = {
  id: 'doc-1',
  documentName: 'Alpha healthcheck',
  recommendations: [
    { id: SAVED, severity: 'PRIORITY IMPROVEMENTS REQUIRED', title: 'Quarantine', comment: 'Turn on device quarantine.' },
    { id: OTHER, severity: 'BEST PRACTICE ADJUSTMENTS', comment: 'Review agents.' },
    { id: 'rec-123', severity: 'BEST PRACTICE ADJUSTMENTS', comment: 'Not saved yet.' },
  ],
} as unknown as SamDocument;

const show = async (dirty = false) => {
  const container = document.createElement('div');
  document.body.appendChild(container);
  await act(async () => createRoot(container).render(<AdviceTab draft={doc} canEdit={false} dirty={dirty} setEditingRec={() => {}} />));
  return container;
};
const createButtons = (c: HTMLElement) => [...c.querySelectorAll('button')].filter((b) => b.textContent?.includes('Create case'));

beforeEach(() => {
  canWrite = true;
  document.body.innerHTML = '';
  apiJson.mockReset();
  apiJson.mockImplementation(async (url: string, _role: string, options?: { method?: string; body?: unknown }) => {
    if (url.endsWith('/advice-cases'))
      return { customer: 'Alpha Ltd', serviceNowAccount: 'a01', items: [{ recommendationId: OTHER, status: 'NotSent', raisedBy: 'Pat', raisedAt: '2026-12-23T10:00:00Z' }] };
    if (url === '/cases/categories') return [{ category: 'Product guidance', subcategories: ['Health check follow-up'] }];
    if (options?.method === 'POST') return { recommendationId: SAVED, status: 'NotSent', raisedBy: 'Me', raisedAt: '2026-12-23T11:00:00Z' };
    throw new Error(`unexpected ${url}`);
  });
});

describe('AdviceTab Create case (issue #434)', () => {
  it('shows a drafted case on its item and offers Create case only on saved items without one', async () => {
    const c = await show();
    expect(c.textContent).toContain('Case drafted · not sent');
    const buttons = createButtons(c);
    expect(buttons).toHaveLength(2);
    expect(buttons.map((b) => b.disabled)).toEqual([false, true]);
  });

  it('confirms with the item pre-filled, saves it as not sent, and then shows its status', async () => {
    const c = await show();
    await act(async () => createButtons(c)[0].click());
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain('Alpha Ltd');
    expect(dialog.textContent).toContain('a01');
    expect(dialog.textContent).toContain('Nothing is sent to ServiceNow');
    expect((dialog.querySelector('#ac-subject') as HTMLInputElement).value).toBe('Quarantine');
    expect((dialog.querySelector('#ac-priority') as HTMLSelectElement).value).toBe('3 - Moderate');

    await act(async () => (dialog.querySelector('button[type="submit"]') as HTMLButtonElement).click());

    expect(apiJson).toHaveBeenCalledWith(`/documents/doc-1/advice/${SAVED}/case`, 'CJT', {
      method: 'POST',
      body: expect.objectContaining({ shortDescription: 'Quarantine', priority: '3 - Moderate', category: 'Product guidance', subcategory: 'Health check follow-up' }),
    });
    expect(document.querySelector('[role="dialog"]')).toBeNull();
    expect(createButtons(c)).toHaveLength(1);
    expect(c.textContent?.match(/Case drafted · not sent/g)).toHaveLength(2);
  });

  it('asks for the document to be saved first, and hides Create case from those who cannot create cases', async () => {
    expect(createButtons(await show(true)).every((b) => b.disabled)).toBe(true);
    canWrite = false;
    document.body.innerHTML = '';
    const c = await show();
    expect(createButtons(c)).toHaveLength(0);
    expect(c.textContent).toContain('Case drafted · not sent');
  });

  it('drafts from the comment when the item has no title', () => {
    expect(isSaved(doc.recommendations[2])).toBe(false);
    const d = draftFor(doc.recommendations[1], 'Alpha healthcheck');
    expect(d.shortDescription).toBe('Review agents.');
    expect(d.priority).toBe('4 - Low');
    expect(d.details).toContain('Alpha healthcheck');
  });
});
