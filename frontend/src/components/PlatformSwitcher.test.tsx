import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { PlatformSwitcher } from './PlatformSwitcher';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('PlatformSwitcher', () => {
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

  function open(adminConsoleUrl: string | null) {
    act(() => root.render(<PlatformSwitcher orbitUrl="https://orbit.example/" adminConsoleUrl={adminConsoleUrl} />));
    act(() => container.querySelector('button')!.click());
    return [...container.querySelectorAll('.plat-menu .plat-item b')].map((b) => b.textContent);
  }

  it('lists the admin console at the bottom for admins, in a new tab', () => {
    expect(open('https://admin.example/')).toEqual(['Sync', 'ORBIT', 'Admin console']);
    const link = container.querySelector<HTMLAnchorElement>('a[href="https://admin.example/"]')!;
    expect(link.target).toBe('_blank');
  });

  it('leaves it out for everyone else', () => {
    expect(open(null)).toEqual(['Sync', 'ORBIT']);
  });

  it('says Sync on the logo and to a screen reader', () => {
    open(null);
    expect(container.querySelector('svg.brand-logo text')!.textContent).toBe('Sync');
    expect(container.querySelector('button')!.getAttribute('aria-label')).toBe('Sync. Switch platform');
  });
});
