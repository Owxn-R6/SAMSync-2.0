// @vitest-environment jsdom
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { HelpDrawer } from '../components/HelpDrawer';
import { HELP_CHEAT_SHEETS } from '../data/helpCheatSheets';
import { HelpPage } from './HelpPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const VALID_APP_ROUTES = new Set([
  '/',
  '/accounts',
  '/consultancy',
  '/tasks',
  '/documents',
  '/reporting',
  '/hot',
  '/cases',
  '/problems',
  '/mappings',
  '/data-quality',
  '/mailing-list',
  '/calendar',
  '/releases',
  '/help',
]);

describe('HelpPage', () => {
  let container: HTMLElement;
  let root: Root;

  beforeEach(() => {
    container = document.createElement('main');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => {
      root.render(
        <MemoryRouter>
          <HelpPage />
        </MemoryRouter>
      );
    });
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('renders all cheat sheets with one h1 and Sync terminology', () => {
    expect(container.querySelectorAll('h1')).toHaveLength(1);
    const titles = Array.from(container.querySelectorAll('article h2')).map((h) => h.textContent);
    expect(titles).toEqual(HELP_CHEAT_SHEETS.map((s) => s.title));
    expect(container.textContent).not.toContain('SAMSync');
  });

  it('shows both videos, and nothing in place of one that is not there', () => {
    const sources = () => Array.from(container.querySelectorAll('video')).map((v) => v.getAttribute('src'));
    expect(sources()).toEqual(['/api/help/media/sync-quick-start.mp4', '/api/help/media/orbit-quick-start.mp4']);
    act(() => {
      container.querySelectorAll('video')[1].dispatchEvent(new Event('error'));
    });
    expect(sources()).toEqual(['/api/help/media/sync-quick-start.mp4']);
    expect(container.textContent).not.toContain('ORBIT quick start video');
  });

  it('filters cheat sheets by keyword and shows empty state on no match', async () => {
    const user = userEvent.setup();
    const input = container.querySelector<HTMLInputElement>('#help-filter')!;

    await act(async () => {
      await user.type(input, 'OREF');
    });
    const filteredTitles = Array.from(container.querySelectorAll('article h2')).map((h) => h.textContent);
    expect(filteredTitles).toEqual([
      'Consultancy Projects & SOWs',
      'Keyboard Shortcuts & Terminology',
    ]);

    await act(async () => {
      await user.clear(input);
      await user.type(input, 'zzznomatch');
    });
    expect(container.querySelectorAll('article')).toHaveLength(0);
    expect(container.querySelector('.empty-state')?.textContent).toContain('zzznomatch');

    await act(async () => {
      await user.click(container.querySelector<HTMLButtonElement>('.empty-state button')!);
    });
    expect(container.querySelectorAll('article')).toHaveLength(HELP_CHEAT_SHEETS.length);
  });

  it('only links to valid Sync routes', () => {
    const links = HELP_CHEAT_SHEETS.flatMap((sheet) => sheet.links);
    expect(links.length).toBeGreaterThan(0);
    for (const link of links) {
      expect(VALID_APP_ROUTES.has(link.to)).toBe(true);
    }
    const renderedHrefs = Array.from(container.querySelectorAll<HTMLAnchorElement>('article a')).map((a) =>
      a.getAttribute('href')
    );
    expect(renderedHrefs).toEqual(links.map((l) => l.to));
  });

  it('passes axe accessibility checks (WCAG 2.1 AA)', async () => {
    const results = await axe.run(container, {
      runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'],
      rules: { 'color-contrast': { enabled: false } },
    });
    expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' ')}`)).toEqual([]);
  });
});

describe('HelpDrawer full help link', () => {
  it('links to /help and closes the drawer when clicked', async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);

    act(() => {
      root.render(
        <MemoryRouter>
          <HelpDrawer open={true} onClose={onClose} />
        </MemoryRouter>
      );
    });

    const link = container.querySelector<HTMLAnchorElement>('a[href="/help"]');
    expect(link).not.toBeNull();
    expect(link!.textContent).toBe('Open full help & cheat sheets');
    await act(async () => {
      await user.click(link!);
    });
    expect(onClose).toHaveBeenCalledTimes(1);

    act(() => root.unmount());
    container.remove();
  });
});
