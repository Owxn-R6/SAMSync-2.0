import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { LitBar } from './LitBar';

const fill = (value: number, total: number) => {
  const host = document.createElement('div');
  host.innerHTML = renderToStaticMarkup(<LitBar value={value} total={total} />);
  return host.querySelector<HTMLElement>('.lit-bar-fill');
};

describe('LitBar', () => {
  it('fills to the share of the total', () => {
    expect(fill(3, 12)?.style.width).toBe('25%');
  });

  it('caps at full and shows no fill (or glow) for nothing or no total', () => {
    expect(fill(20, 10)?.style.width).toBe('100%');
    expect(fill(0, 10)).toBeNull();
    expect(fill(5, 0)).toBeNull();
  });
});
