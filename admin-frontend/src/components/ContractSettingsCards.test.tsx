import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const api = vi.hoisted(() => ({
  get: vi.fn(async (url: string) =>
    url === '/api/sla-policies'
      ? { available: true, items: [], defaults: { p1Hours: 4, p2Hours: 8.5, p3Hours: 25.5, p4Hours: 25.5 } }
      : { available: true, items: [] }
  ),
  put: vi.fn(async () => ({})),
}));
vi.mock('../api/adminApi', () => ({ adminApi: api }));

const { SlaPoliciesCard } = await import('./SlaPoliciesCard');
const { ProjectTemplatesCard } = await import('./ProjectTemplatesCard');
const { PlaybooksCard } = await import('./PlaybooksCard');

const setValue = (input: HTMLInputElement, value: string) => {
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
  input.dispatchEvent(new Event('input', { bubbles: true }));
};
const button = (root: Element, text: string) => [...root.querySelectorAll('button')].find((b) => b.textContent === text)!;

describe('contract settings cards (issue #547)', () => {
  it('adds an SLA policy starting from the rule defaults and saves the whole list', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<SlaPoliciesCard />));
    expect(button(container, 'Save').disabled).toBe(true);
    await act(async () => button(container, 'Add policy').click());
    await act(async () => setValue(container.querySelector('[aria-label="Policy name"]')!, ' Gold '));
    await act(async () => setValue(container.querySelector('[aria-label$="P1 hours"]')!, '2'));
    await act(async () => button(container, 'Save').click());
    expect(api.put).toHaveBeenCalledWith('/api/sla-policies', [
      expect.objectContaining({ name: 'Gold', p1Hours: 2, p2Hours: 8.5, p3Hours: 25.5, p4Hours: 25.5 }),
    ]);
    act(() => root.unmount());
    container.remove();
  });

  it('builds a template of tasks with due days and saves it', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<ProjectTemplatesCard />));
    await act(async () => button(container, 'Add template').click());
    await act(async () => setValue(container.querySelector('[aria-label="Template name"]')!, 'Healthcheck'));
    await act(async () => setValue(container.querySelector('[aria-label="Task 1 name"]')!, 'Kick-off'));
    await act(async () => button(container, 'Add task').click());
    await act(async () => setValue(container.querySelector('[aria-label="Task 2 name"]')!, 'Report'));
    await act(async () => setValue(container.querySelector('[aria-label="Task 2 due days"]')!, '10'));
    await act(async () => button(container, 'Save').click());
    expect(api.put).toHaveBeenCalledWith('/api/project-templates', [
      expect.objectContaining({
        name: 'Healthcheck',
        tasks: [
          { name: 'Kick-off', estimatedHours: 4, dueDays: 0 },
          { name: 'Report', estimatedHours: 4, dueDays: 10 },
        ],
      }),
    ]);
    act(() => root.unmount());
    container.remove();
  });

  it('builds a playbook of tasks with due days and who each goes to (issue #551)', async () => {
    const container = document.body.appendChild(document.createElement('div'));
    const root = createRoot(container);
    await act(async () => root.render(<PlaybooksCard />));
    await act(async () => button(container, 'Add playbook').click());
    await act(async () => setValue(container.querySelector('[aria-label="Playbook name"]')!, ' At-risk '));
    await act(async () => setValue(container.querySelector('[aria-label="Task 1 name"]')!, 'Call the customer'));
    await act(async () => button(container, 'Add task').click());
    await act(async () => setValue(container.querySelector('[aria-label="Task 2 name"]')!, 'Review'));
    await act(async () => setValue(container.querySelector('[aria-label="Task 2 due days"]')!, '7'));
    await act(async () => button(container, 'Save').click());
    expect(api.put).toHaveBeenCalledWith('/api/playbooks', [
      expect.objectContaining({
        name: 'At-risk',
        tasks: [
          { name: 'Call the customer', dueDays: 0, assignTo: 'SamSupport' },
          { name: 'Review', dueDays: 7, assignTo: 'SamSupport' },
        ],
      }),
    ]);
    act(() => root.unmount());
    container.remove();
  });
});
