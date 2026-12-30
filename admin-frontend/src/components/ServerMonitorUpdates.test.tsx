import axe from 'axe-core';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { ServerMonitorUpdates } from './ServerMonitorUpdates';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn() },
}));

const server = (id: string, serverName: string, more: object = {}) => ({
  id, serverName, customers: ['Contoso'], updatesOff: false, agentVersion: '2.1.50', updateVersion: null, updateState: null, updateError: null,
  settingsError: null, settingsRevision: 0, appliedRevision: 0, testGroup: true, installNow: false, blocked: false,
  reported: { intervalSeconds: 300, purpose: 'SLM', services: ['Svc'], folders: [] }, pending: null, ...more,
});

const updates = {
  demo: false,
  signedReleases: true,
  release: { version: '2.1.57', state: 'Testing', paused: false, builtAt: '2026-12-03T10:00:00Z', healthyTestServers: 1 },
  downloaded: null,
  servers: [server('s1', 'APP01'), server('s2', 'APP02', { blocked: true, updateState: 'rolledBack', updateVersion: '2.1.57' }), server('s3', 'OLD01', { agentVersion: null, reported: null })],
  customers: [{ id: 'c1', name: 'Contoso', updatesOn: true }],
};

let host: HTMLDivElement;
let root: Root;
const button = (label: string) => [...document.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent) === label)!;
const click = (el: Element) => act(async () => (el as HTMLElement).click());
const show = (data: object) => {
  vi.mocked(adminApi.get).mockResolvedValue(data as never);
  return act(async () => root.render(<ServerMonitorUpdates />));
};

beforeEach(() => {
  vi.mocked(adminApi.post).mockReset().mockResolvedValue({ message: 'Done.' } as never);
  vi.mocked(adminApi.put).mockReset().mockResolvedValue({ message: 'Sent.' } as never);
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});
afterEach(() => {
  act(() => root.unmount());
  document.body.innerHTML = '';
});

describe('server monitor updates', () => {
  it('lists releases, servers and customers accessibly', async () => {
    await show(updates);
    expect(host.textContent).toContain('built 3 Dec 2026');
    expect(host.textContent).toContain('Needs a manual install');
    expect(host.textContent).toContain('Rolled back (2.1.57)');
    const results = await axe.run(host, { runOnly: ['wcag2a', 'wcag2aa', 'wcag21aa'], rules: { 'color-contrast': { enabled: false } } });
    expect(results.violations.map((v) => v.id)).toEqual([]);

    await click(button('Retry APP02'));
    expect(adminApi.post).toHaveBeenCalledWith('/api/server-monitor/servers/retry', { serverIds: ['s2'] });
  });

  it('says what a server is waiting for, and stops once it has the release (issue #774)', async () => {
    const done = { agentVersion: '2.1.57', updateVersion: '2.1.57', updateState: 'healthy', installNow: true };
    await show({ ...updates, servers: [server('s1', 'APP01'), server('s2', 'APP02', { installNow: true }), server('s3', 'APP03', done), server('s4', 'APP04', { testGroup: false })] });
    const cells = [...host.querySelectorAll('tbody tr')].map((row) => row.querySelectorAll('td')[3].textContent);
    expect(cells).toEqual(['2.1.57 waits for 20:00 to 06:00 (UK)', 'Installing 2.1.57 at the next check-in', 'Healthy (2.1.57)', '-']);
  });

  it('asks before releasing to everyone and before installing on more than one server', async () => {
    await show(updates);
    await click(button('Release to everyone'));
    expect(adminApi.post).not.toHaveBeenCalled();
    expect(document.querySelector('[role="dialog"]')!.textContent).toContain('Release 2.1.57 to everyone?');
    await click(button('Cancel'));
    expect(adminApi.post).not.toHaveBeenCalled();

    await click(host.querySelector('input[aria-label="Select APP01"]')!);
    await click(host.querySelector('input[aria-label="Select APP02"]')!);
    await click(button('Install now (2)'));
    expect(document.querySelector('[role="dialog"]')!.textContent).toContain('Install now on 2 servers?');
    await click([...document.querySelectorAll('[role="dialog"] button')].find((b) => b.textContent === 'Install now')!);
    expect(adminApi.post).toHaveBeenCalledWith('/api/server-monitor/servers/install-now', { serverIds: ['s1', 's2'] });
  });

  it('sends only the ticked settings', async () => {
    await show(updates);
    await click(button('Settings for APP01'));
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain('Reports now: 300 seconds');
    expect(button('Send settings').disabled).toBe(true);
    await click([...dialog.querySelectorAll('label')].find((l) => l.textContent!.includes('Change role'))!.querySelector('input')!);
    await click(button('Send settings'));
    expect(adminApi.put).toHaveBeenCalledWith('/api/server-monitor/servers/settings', { serverIds: ['s1'], purpose: 'SLM' });
  });

  it('is switched off on demo data and says when signing is not set up', async () => {
    await show({ ...updates, demo: true, signedReleases: false, release: null });
    expect(host.textContent).toContain("Signed releases aren't set up yet");
    expect(button('Check for new release').disabled).toBe(true);
    expect(button('Settings for APP01').disabled).toBe(true);
  });
});
