import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { allPlatforms, platformSummary } from '../data/accountFieldOptions';
import type { Account } from '../types';
import { AccountPlatformsField } from './AccountPlatformsField';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const start = { id: 'a1', platform: 'Snow Atlas', platformLocation: 'UK South' } as Account;
let last = start;

function Harness({ canWrite }: { canWrite: boolean }) {
  const [draft, setDraft] = useState(start);
  return (
    <AccountPlatformsField draft={draft} canWrite={canWrite}
      patch={(fields) => { last = { ...draft, ...fields }; setDraft(last); }} />
  );
}

describe('AccountPlatformsField', () => {
  let container: HTMLDivElement;
  let root: Root;
  const chips = () => [...container.querySelectorAll('.badge')].map((c) => c.textContent);
  const button = (name: string) =>
    [...container.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent) === name)!;
  const click = (el: HTMLElement) => act(() => el.click());
  const pick = (field: HTMLElement, label: string) => {
    click(field);
    click([...field.closest('.combobox')!.querySelectorAll<HTMLElement>('[role="option"]')].find((o) => o.textContent === label)!);
  };

  beforeEach(() => {
    last = start;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows chips and adds, picks the main one and removes', () => {
    act(() => root.render(<Harness canWrite />));
    expect(chips()).toEqual(['Snow Atlas · UK South (main)']);

    click(button('Add platform'));
    expect(last.platforms).toHaveLength(2);
    expect(last.platform).toBe('Snow Atlas');

    click(container.querySelectorAll<HTMLInputElement>('input[type="radio"]')[1]);
    expect([last.platform, last.platformLocation]).toEqual(['SPE', '']);
    expect(chips()).toEqual(['SPE (main)', 'Snow Atlas · UK South']);

    // Removing the main one hands main to what's left
    click(button('Remove SPE'));
    expect([last.platform, last.platformLocation]).toEqual(['Snow Atlas', 'UK South']);
    click(button('Remove Snow Atlas'));
    expect([last.platform, last.platforms]).toEqual(['', []]);
  });

  it('refuses a change that would repeat another row, and says so', () => {
    act(() => root.render(<Harness canWrite />));
    click(button('Add platform'));
    const select = container.querySelector<HTMLElement>('[aria-label="Platform 2"]')!;
    pick(select, 'Snow Atlas');
    expect(last.platforms?.[1].platform).toBe('Snow Atlas'); // no location yet, so it differs from the main row
    pick(container.querySelector<HTMLElement>('[aria-label="Location of platform 2"]')!, 'UK South');
    expect(container.querySelector('[role="alert"]')?.textContent).toContain('Snow Atlas · UK South is already listed');
    expect(last.platforms).toHaveLength(2);
    expect(last.platforms?.[1].location).toBe('');
  });

  it('is chips only for someone who cannot edit', () => {
    act(() => root.render(<Harness canWrite={false} />));
    expect(chips()).toEqual(['Snow Atlas · UK South (main)']);
    expect(container.querySelector('button')).toBeNull();
  });

  it('counts the other platforms, main first', () => {
    const account = { platform: 'Dex', platforms: [{ platform: 'Zluri', location: '', isMain: false }] };
    expect(platformSummary(account)).toBe('Dex +1');
    expect(allPlatforms(account).map((p) => p.platform)).toEqual(['Dex', 'Zluri']);
  });
});
