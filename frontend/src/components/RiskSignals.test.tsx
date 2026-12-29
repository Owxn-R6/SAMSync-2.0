import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const factors = [
  { key: 'caseSpike', label: 'Cases up 80% on the 90-day average', facts: '2026-03:4', tab: 'cases', cases: [{ id: 'c1', caseNumber: 'CS1', accountName: 'Contoso', shortDescription: 'Agent offline' }] },
  { key: 'noActivity', label: 'No activity for 70 days', facts: '2026-01-01', tab: 'timeline' },
];
const fetchMock = vi.fn(async () => ({ data: factors as unknown, fromApi: true }));
const postMock = vi.fn().mockResolvedValue(undefined);
vi.mock('../api/client', () => ({ fetchWithFallback: fetchMock, apiJson: postMock }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Support' }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => {} }) }));

const { RiskSignals } = await import('./RiskSignals');
const { useRiskFactors } = await import('./useRiskFactors');
const openTab = vi.fn();
const Harness = ({ canWrite }: { canWrite: boolean }) => {
  const risk = useRiskFactors('a1', 0);
  return <RiskSignals factors={risk.factors} canWrite={canWrite} onOpenTab={openTab} onKnown={risk.markKnown} />;
};

describe('RiskSignals', () => {
  let container: HTMLDivElement;
  let root: Root;
  const render = async (canWrite = true) => {
    await act(async () => root.render(<Harness canWrite={canWrite} />));
  };
  const button = (text: string) => Array.from(container.querySelectorAll('button')).find((b) => b.textContent === text)!;
  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    fetchMock.mockClear();
    postMock.mockClear();
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('lists each factor with a way to its records, and marks one as known with a reason', async () => {
    await render();
    expect(container.textContent).toContain('Cases up 80% on the 90-day average');
    expect((await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })).violations).toEqual([]);
    await act(async () => button('See the timeline').click());
    expect(openTab).toHaveBeenCalledWith('timeline');

    await act(async () => container.querySelector<HTMLButtonElement>('[aria-label="Mark as known: No activity for 70 days"]')!.click());
    const input = container.querySelector('input')!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, ' Summer break ');
      input.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await act(async () => button('Save').click());
    expect(postMock).toHaveBeenCalledWith('/renewals/risk/known', 'Support', { method: 'POST', body: { accountId: 'a1', factor: 'noActivity', reason: 'Summer break' } });
    expect(fetchMock).toHaveBeenCalledTimes(2); // read again after saving
  });

  it('offers no marking to somebody who can only read, and shows nothing without a list', async () => {
    await render(false);
    expect(container.textContent).not.toContain('Mark as known');
    fetchMock.mockResolvedValueOnce({ data: { old: 'api' }, fromApi: true });
    act(() => root.unmount());
    root = createRoot(container);
    await render();
    expect(container.textContent).toBe('');
  });
});
