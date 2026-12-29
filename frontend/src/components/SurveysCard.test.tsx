import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const detail = {
  accountId: 'a1',
  summary: { npsResponses: 4, promoters: 2, detractors: 1, nps: 25, csatResponses: 3, csatAverage: 4.3, lastResponseOn: '2026-12-20' },
  contacts: [
    { contactId: 'c1', fullName: 'Alex Doe', suppressed: true, latestNps: { score: 10, respondedOn: '2026-12-20' }, latestCsat: null },
    { contactId: 'c2', fullName: 'Sam Roe', suppressed: false, latestNps: null, latestCsat: null },
  ],
  responses: [{ id: 'r1', contactId: 'c1', contactName: 'Alex Doe', surveyType: 'NPS', score: 10, comment: 'Really helpful', respondedOn: '2026-12-20', source: 'Import' }],
};
const apiJson = vi.fn<(...args: unknown[]) => Promise<unknown>>(async () => detail);
vi.mock('../api/client', () => ({ apiJson: (...args: unknown[]) => apiJson(...args) }));
let perms = new Set<string>();
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Consultant', can: (p: string) => perms.has(p) }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => undefined }) }));

const { SurveysCard } = await import('./SurveysCard');

async function render() {
  const container = document.createElement('div');
  const root = createRoot(container);
  await act(async () => root.render(<SurveysCard accountId="a1" />));
  return { container, unmount: () => act(() => root.unmount()) };
}

describe('NPS and CSAT card', () => {
  beforeEach(() => {
    perms = new Set(['accounts:write']);
    apiJson.mockClear();
    apiJson.mockImplementation(async () => detail);
  });

  it('shows the account NPS and CSAT, each answering contact, and flags one who opted out', async () => {
    const { container, unmount } = await render();
    const text = container.textContent!;
    expect(apiJson).toHaveBeenCalledWith('/contact-surveys/a1', 'Consultant');
    expect(text).toContain('+25');
    expect(text).toContain('4 answers: 2 promoters, 1 detractor');
    expect(text).toContain('4.3 of 5');
    expect(text).toContain('10 on 20 Dec 2026');
    expect(text).toContain('Opted out');
    expect(text).not.toContain('Sam Roe'); // no answers, not opted out
    expect(text).toContain('imported');
    expect(container.querySelector('[aria-label^="Delete"]')).toBeNull(); // no delete right
    unmount();
  });

  it('adds an answer with a number for the score', async () => {
    const { container, unmount } = await render();
    const add = [...container.querySelectorAll('button')].find((b) => b.textContent === 'Add answer')!;
    await act(async () => add.click());
    const score = container.querySelector('#survey-score') as HTMLInputElement;
    expect(score.max).toBe('10');
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(score, '9');
      score.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => container.querySelector('form')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })));
    expect(apiJson).toHaveBeenCalledWith('/contact-surveys/a1', 'Consultant', {
      method: 'POST',
      body: expect.objectContaining({ contactId: 'c1', surveyType: 'NPS', score: 9, comment: null }),
    });
    unmount();
  });

  it('shows nothing when the API answers without a summary', async () => {
    apiJson.mockImplementation(async () => []);
    const { container, unmount } = await render();
    expect(container.textContent).toBe('');
    unmount();
  });
});
