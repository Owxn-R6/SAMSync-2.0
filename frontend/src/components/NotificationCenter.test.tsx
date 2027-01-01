import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Lead', can: () => false, isAuthenticatedMode: true }) }));
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ users: [] }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast: () => {} }) }));
vi.mock('./sseReconnect', () => ({ openReconnectingEventSource: () => ({ close: () => {} }) }));

const { NotificationCenter } = await import('./NotificationCenter');

const note = (id: string, eventType: string, title: string) => ({
  id, eventType, title, sourceApp: 'samsync', message: 'm', isRead: false, createdAt: '2026-01-01T00:00:00Z',
});
const prefs = {
  inApp: true, email: false, teams: false, morningSummaryEnabled: true, mutedTypes: [],
  types: [
    { key: 'samsync.escalation.lead', label: 'Cases escalated to you', locked: true },
    { key: 'samsync.renewal.expired', label: 'Expired renewals', locked: false },
  ],
};

describe('NotificationCenter types', () => {
  let container: HTMLDivElement;
  let root: Root;
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const body = url.endsWith('/preferences')
      ? init?.body ? JSON.parse(init.body as string) : prefs
      : url.endsWith('/summary')
        ? { unreadCount: 2, totalCount: 2 }
        : [note('1', 'samsync.escalation.lead', 'Escalation here'), note('2', 'samsync.renewal.expired', 'Renewal here')];
    return Promise.resolve({ ok: true, json: () => Promise.resolve(body) });
  });

  beforeEach(async () => {
    vi.stubGlobal('fetch', fetchMock);
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => root.render(<MemoryRouter><NotificationCenter apiConnected /></MemoryRouter>));
    await act(async () => container.querySelector<HTMLButtonElement>('.notif-bell-btn')!.click());
  });

  afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
  });

  it('filters the bell by type', async () => {
    const select = container.querySelector<HTMLSelectElement>('select[aria-label="Filter by type"]')!;
    await act(async () => {
      select.value = 'samsync.renewal.expired';
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });
    expect(container.querySelector('.notif-list')!.textContent).toContain('Renewal here');
    expect(container.querySelector('.notif-list')!.textContent).not.toContain('Escalation here');
  });

  it('goes back to the bell when Escape closes it', async () => {
    const select = container.querySelector<HTMLSelectElement>('select[aria-label="Filter by type"]')!;
    select.focus();
    await act(async () => select.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })));
    expect(container.querySelector('.notif-list')).toBeNull();
    expect(document.activeElement).toBe(container.querySelector('.notif-bell-btn'));
  });

  it('shows urgent types locked on and saves a type switched off', async () => {
    await act(async () => container.querySelector<HTMLButtonElement>('[title="Notification preferences"]')!.click());
    const [urgent, renewals] = [...container.querySelectorAll<HTMLInputElement>('.notif-pref-types input')];
    expect(urgent.disabled && urgent.checked).toBe(true);
    await act(async () => renewals.click());
    const put = fetchMock.mock.calls.find(([, init]) => init?.method === 'PUT')!;
    expect(JSON.parse(put[1]!.body as string).mutedTypes).toEqual(['samsync.renewal.expired']);
  });
});
