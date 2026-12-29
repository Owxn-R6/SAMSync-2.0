import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const sample = [
  {
    id: 'tpl-1',
    name: 'Incident update',
    category: 'Incident',
    subject: '[Incident] {{platform}} for {{customerName}}',
    body: 'Hi {{contactName}}, reported {{date}}.',
    isActive: true,
  },
];

const api = vi.hoisted(() => ({
  get: vi.fn(async () => sample),
  post: vi.fn(async () => ({})),
  put: vi.fn(async () => ({})),
  del: vi.fn(async () => undefined),
}));
vi.mock('../api/adminApi', () => ({ adminApi: api }));

const { EmailTemplatesCard } = await import('./EmailTemplatesCard');

const setInput = (el: HTMLInputElement | HTMLTextAreaElement, value: string) => {
  const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('input', { bubbles: true }));
};
const setSelect = (el: HTMLSelectElement, value: string) => {
  Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(el, value);
  el.dispatchEvent(new Event('change', { bubbles: true }));
};
const btn = (root: Element, text: string) => [...root.querySelectorAll('button')].find((b) => b.textContent === text)!;

describe('EmailTemplatesCard (issue #595)', () => {
  beforeEach(() => {
    api.get.mockClear();
    api.post.mockClear();
    api.put.mockClear();
    api.del.mockClear();
  });

  it('lists, creates, edits, toggles and removes shared email templates', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<EmailTemplatesCard />));
    expect(container.textContent).toContain('Incident update');
    expect(container.textContent).toContain('Active');

    // Create
    await act(async () => btn(container, 'New template').click());
    await act(async () => {
      setInput(container.querySelector('#et-name')!, 'Maintenance window');
      setSelect(container.querySelector('#et-category')!, 'Maintenance');
      setInput(container.querySelector('#et-subject')!, 'Maintenance on {{date}}');
      setInput(container.querySelector('#et-body')!, 'Hi {{contactName}}, planned work.');
    });
    await act(async () => btn(container, 'Create template').click());
    expect(api.post).toHaveBeenCalledWith('/api/email-templates', {
      name: 'Maintenance window',
      category: 'Maintenance',
      subject: 'Maintenance on {{date}}',
      body: 'Hi {{contactName}}, planned work.',
      isActive: true,
    });

    // Edit
    await act(async () => btn(container, 'Edit').click());
    await act(async () => setInput(container.querySelector('#et-name')!, 'Updated incident'));
    await act(async () => btn(container, 'Save changes').click());
    expect(api.put).toHaveBeenCalledWith('/api/email-templates/tpl-1', expect.objectContaining({ name: 'Updated incident' }));

    // Deactivate
    await act(async () => btn(container, 'Deactivate').click());
    expect(api.put).toHaveBeenCalledWith('/api/email-templates/tpl-1', expect.objectContaining({ isActive: false }));

    // Remove
    // Remove asks first, in the app's own dialog
    await act(async () => btn(container, 'Remove').click());
    expect(api.del).not.toHaveBeenCalled();
    await act(async () => btn(document.querySelector('[role="dialog"], [role="alertdialog"]')!, 'Remove').click());
    expect(api.del).toHaveBeenCalledWith('/api/email-templates/tpl-1');

    act(() => root.unmount());
    container.remove();
  });
});
