import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it } from 'vitest';
import { AccountHealthBadge } from './AccountHealthBadge';
import { AccountHealth } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const health: AccountHealth = {
  accountId: 'a1',
  score: 60,
  rag: 'Amber',
  signals: [
    { key: 'agedCases', label: 'Cases open 30+ days', fired: true, value: '2 open', points: 15 },
    { key: 'renewalNoNotice', label: 'Renewal due, no notice served', fired: true, value: '45 days to renewal', points: 25 },
    { key: 'currentlyHot', label: 'Currently HOT', fired: false, value: 'No', points: 0 },
  ],
};

function render(h: AccountHealth | undefined) {
  const container = document.createElement('div');
  act(() => createRoot(container).render(<AccountHealthBadge health={h} />));
  return container;
}

describe('AccountHealthBadge', () => {
  it('shows the RAG and score, and lists only the signals that fired with their values', () => {
    const c = render(health);
    expect(c.querySelector('summary')!.textContent).toBe('Health Amber · 60');
    expect(c.querySelector('summary')!.className).toContain('badge-amber');
    const items = [...c.querySelectorAll('li')].map((li) => li.textContent);
    expect(items).toEqual(['Cases open 30+ days: 2 open -15', 'Renewal due, no notice served: 45 days to renewal -25']);
    expect(c.querySelector('details')!.title).toContain('Renewal due, no notice served: 45 days to renewal (-25)');
    expect(c.textContent).not.toContain('Currently HOT');
  });

  it('says so when nothing fired, and shows nothing before health has loaded', () => {
    expect(render({ ...health, score: 100, rag: 'Green', signals: [] }).textContent).toContain('No warning signals.');
    expect(render(undefined).innerHTML).toBe('');
  });
});
