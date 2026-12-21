import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { OrbitIndicatorsCard } from './OrbitIndicatorsCard';
import { orbitDate } from './orbitIndicators';
import { ScoreRing } from './ScoreRing';
import { OrbitIndicators } from '../types';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const health = {
  score: 68,
  band: 'amber' as const,
  checkedAt: '2026-12-15T08:00:00Z',
  trend: -3,
  capped: false,
  target: 70,
  reportingPct: 72.6,
  topFix: 'Extender EXT-01 is stopped: restart it and check its log.',
  ownTarget: null,
};

describe('OrbitIndicatorsCard', () => {
  let container: HTMLDivElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  const render = (data: OrbitIndicators | null, url: string | null = null) =>
    act(() => root.render(<OrbitIndicatorsCard data={data} orbitUrl={url} />));

  it("shows ORBIT's saved score, band and fix as they are", () => {
    render({ status: 'ok', technicalHealth: health, engagement: null });
    const tile = container.querySelector('[data-testid="orbit-technical-health"]')!;
    expect(tile.querySelector('.orbit-score')!.textContent).toBe('68');
    expect(tile.querySelector('.orbit-score')!.className).toContain('orbit-amber');
    expect(tile.textContent).toContain('Need attention');
    expect(tile.textContent).toContain('-3 since last week');
    expect(tile.textContent).toContain('72% of devices reporting (target 70%)');
    expect(tile.textContent).toContain('Biggest fix: Extender EXT-01 is stopped');
    expect(tile.textContent).toContain('Read by ORBIT on 15 Dec 2026');
    expect(tile.getAttribute('title')).toBeNull();
  });

  it('leaves engagement blank when ORBIT has none', () => {
    render({ status: 'ok', technicalHealth: health, engagement: null });
    const tile = container.querySelector('[data-testid="orbit-engagement"]')!;
    expect(tile.querySelector('.orbit-score')!.textContent).toBe('–');
    expect(tile.querySelector('.orbit-score')!.getAttribute('data-scored')).toBe('no');
    expect(tile.textContent).toContain('Not scored');
    expect(tile.textContent).not.toContain('Left blank');
    expect(tile.querySelector('.orbit-tile-note')).toBeNull();
    expect(tile.getAttribute('title')).toBe("ORBIT hasn't scored this customer yet.");
  });

  it('shows engagement once ORBIT has saved one', () => {
    render({ status: 'ok', technicalHealth: null, engagement: { score: 81, band: 'green', checkedAt: '2026-12-14T00:00:00Z' } });
    const tile = container.querySelector('[data-testid="orbit-engagement"]')!;
    expect(tile.querySelector('.orbit-score')!.textContent).toBe('81');
    expect(tile.textContent).toContain('Engaged');
    const health0 = container.querySelector('[data-testid="orbit-technical-health"]')!;
    expect(health0.querySelector('.orbit-score')!.textContent).toBe('–');
    expect(health0.textContent).not.toContain("ORBIT hasn't scored");
    expect(health0.getAttribute('title')).toBe("ORBIT hasn't scored this customer yet.");
    expect(tile.getAttribute('title')).toBeNull();
  });

  it('shows a dash, not a number, when ORBIT could not score', () => {
    render({ status: 'ok', technicalHealth: { ...health, score: null, band: 'unknown' }, engagement: null });
    const tile = container.querySelector('[data-testid="orbit-technical-health"]')!;
    expect(tile.querySelector('.orbit-score')!.textContent).toBe('–');
    expect(tile.textContent).toContain('Not scored');
    expect(tile.getAttribute('title')).toBe("ORBIT couldn't measure enough to give a score.");
  });

  it('says when the customer has their own target in ORBIT', () => {
    render({ status: 'ok', technicalHealth: { ...health, ownTarget: 80 }, engagement: null });
    expect(container.textContent).toContain('their own 80% target');
  });

  it('shows both fields as a dash, explained on hover, until ORBIT scores the customer', () => {
    render({ status: 'not-in-orbit', technicalHealth: null, engagement: null });
    const scores = [...container.querySelectorAll('.orbit-score')].map((x) => x.textContent);
    expect(scores).toEqual(['–', '–']);
    expect(container.querySelectorAll('.badge-gray')).toHaveLength(2);
    expect(container.querySelectorAll('.orbit-tile-note')).toHaveLength(0);
    const hints = [...container.querySelectorAll('.orbit-tile')].map((x) => x.getAttribute('title'));
    expect(hints).toEqual(["ORBIT hasn't scored this customer yet.", "ORBIT hasn't scored this customer yet."]);
    expect(container.querySelectorAll('.orbit-tile-unscored')).toHaveLength(2);

    render({ status: 'unavailable', technicalHealth: null, engagement: null });
    expect([...container.querySelectorAll('.orbit-score')].map((x) => x.textContent)).toEqual(['–', '–']);
    expect(container.querySelector('.orbit-tile')!.getAttribute('title')).toBe("ORBIT's data can't be read here right now.");

    render(null);
    expect(container.textContent).toContain('Reading ORBIT');
  });

  it('has an Open in ORBIT button when ORBIT can be linked', () => {
    render({ status: 'not-in-orbit', technicalHealth: null, engagement: null }, 'https://orbit.example/northstar/index.html#account=abc');
    const a = container.querySelector('a')!;
    expect(a.textContent).toContain('Open in ORBIT');
    expect(a.getAttribute('href')).toBe('https://orbit.example/northstar/index.html#account=abc');
    expect(a.getAttribute('rel')).toBe('noopener noreferrer');

    render({ status: 'not-in-orbit', technicalHealth: null, engagement: null }, null);
    expect(container.querySelector('a')).toBeNull();
  });

  it('draws a ring with a lit tip for a score, and an empty ring without one', () => {
    act(() => root.render(<ScoreRing score={25} band="red">25</ScoreRing>));
    const tip = container.querySelector('.score-ring-tip')!;
    expect(container.querySelector('.score-ring')!.className).toContain('ring-red');
    // A quarter of the way round
    expect(Number(tip.getAttribute('cx'))).toBeCloseTo(40);
    expect(Number(tip.getAttribute('cy'))).toBeCloseTo(74);

    act(() => root.render(<ScoreRing score={null} band="unknown">–</ScoreRing>));
    expect(container.querySelector('.score-ring-tip')).toBeNull();
    expect(container.querySelector('.score-ring-groove')).not.toBeNull();
  });
});

describe('orbitDate', () => {
  it('formats ORBIT times and ignores anything else', () => {
    expect(orbitDate('2026-12-15T23:30:00Z')).toBe('15 Dec 2026');
    expect(orbitDate('not a date')).toBeNull();
    expect(orbitDate(null)).toBeNull();
  });
});
