import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const api = vi.hoisted(() => ({ get: vi.fn(), post: vi.fn(), put: vi.fn() }));
vi.mock('../api/adminApi', () => ({ adminApi: api }));

const { NotificationDeliveryCard } = await import('./NotificationDeliveryCard');

// Issue #28
describe('NotificationDeliveryCard', () => {
  it('shows failing notifications with their error, and offers Retry only once the engine gave up', async () => {
    const at = '2026-12-25T10:00:00Z';
    api.get.mockResolvedValue({
      available: true, pending: 1, retrying: 1, deadLetter: 1,
      events: [
        { id: 'a', sourceApp: 'samsync', eventType: 'samsync.automation.email', status: 'DeadLetter', attempts: 5, lastError: 'smtp to user 1: The email server refused it (SMTP 550)', createdAt: at },
        { id: 'b', sourceApp: 'samsync', eventType: 'samsync.admin.direct', status: 'Pending', attempts: 2, lastError: 'webhook to user 2: HTTP 503', createdAt: at },
      ],
    });
    api.post.mockResolvedValue({ retried: true });
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<NotificationDeliveryCard />));

    expect(container.textContent).toContain('1 waiting, 1 retrying, 1 given up');
    expect(container.textContent).toContain('SMTP 550');
    const buttons = [...container.querySelectorAll('button')];
    expect(buttons).toHaveLength(1);
    await act(async () => buttons[0].click());
    expect(api.post).toHaveBeenCalledWith('/api/notification-outbox/a/retry');
    expect(api.get).toHaveBeenCalledTimes(2);
    act(() => root.unmount());
  });
});
