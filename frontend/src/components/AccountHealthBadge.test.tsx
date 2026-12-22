import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it } from 'vitest';
import { AccountHealthBadge } from './AccountHealthBadge';
import { HealthDot } from './HealthDot';
import { byRisk, isAtRisk } from './accountHealth';
import { AccountHealth } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const health: AccountHealth = {
  accountId: 'a1',
  score: 60,
  rag: 'Amber',
  checkedAt: '2026-12-15T07:00:00Z',
  signals: [
    { key: 'agedCases', label: 'Cases open 30+ days', fired: true, value: '2 open' },
    { key: 'renewalNoNotice', label: 'Renewal due, no notice served', fired: true, value: '45 days to renewal' },
    { key: 'currentlyHot', label: 'Currently HOT', fired: false, value: 'No' },
  ],
};
const unscored: AccountHealth = { ...health, score: null, rag: null, checkedAt: null };

function render(node: React.ReactNode) {
  const container = document.createElement('div');
  act(() => createRoot(container).render(node));
  return container;
}

describe('AccountHealthBadge', () => {
  it("shows ORBIT's score and colour, and lists only the warning signs that fired, with no points", () => {
    const c = render(<AccountHealthBadge health={health} />);
    expect(c.querySelector('summary')!.textContent).toBe('Health Amber · 60');
    expect(c.querySelector('summary')!.className).toContain('badge-amber');
    expect(c.textContent).toContain('Scored by ORBIT on 15 Dec 2026.');
    const items = [...c.querySelectorAll('li')].map((li) => li.textContent);
    expect(items).toEqual(['Cases open 30+ days: 2 open', 'Renewal due, no notice served: 45 days to renewal']);
    expect(c.querySelector('details')!.title).toContain('Renewal due, no notice served: 45 days to renewal');
    expect(c.textContent).not.toContain('Currently HOT');
  });

  it("says it isn't scored yet rather than guessing, and still lists the warning signs", () => {
    const c = render(<AccountHealthBadge health={unscored} />);
    expect(c.querySelector('summary')!.textContent).toBe('Health not scored yet');
    expect(c.querySelector('summary')!.className).toContain('badge-gray');
    expect(c.textContent).toContain("ORBIT hasn't scored this customer yet.");
    expect(c.querySelectorAll('li')).toHaveLength(2);
  });

  it('says so when nothing fired, and shows nothing before health has loaded', () => {
    expect(render(<AccountHealthBadge health={{ ...health, score: 100, rag: 'Green', signals: [] }} />).textContent).toContain('No warning signs.');
    expect(render(<AccountHealthBadge health={undefined} />).innerHTML).toBe('');
  });
});

describe('HealthDot', () => {
  it('shows the colour, word and number, or Not scored', () => {
    expect(render(<HealthDot health={health} />).textContent).toBe('Amber60');
    const c = render(<HealthDot health={unscored} />);
    expect(c.textContent).toBe('Not scored');
    expect(c.querySelector('.dot-muted')).not.toBeNull();
  });
});

describe('who is at risk', () => {
  it('is Red and Amber in ORBIT, lowest first, then unscored customers with warning signs, never Green', () => {
    const quiet: AccountHealth = { ...unscored, accountId: 'quiet', signals: [] };
    const one: AccountHealth = { ...unscored, accountId: 'one', signals: unscored.signals.slice(0, 1) };
    const red: AccountHealth = { ...health, accountId: 'red', score: 20, rag: 'Red', signals: [] };
    const green: AccountHealth = { ...health, accountId: 'green', score: 90, rag: 'Green' };
    const order = [quiet, one, unscored, green, health, red].filter(isAtRisk).sort(byRisk).map((h) => h.accountId + (h.score ?? ''));
    expect(order).toEqual(['red20', 'a160', 'a1', 'one']);
  });
});
