import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const retryLoad = vi.fn();
const showToast = vi.fn();
const apiJson = vi.fn();
vi.mock('../context/SamSyncDataContext', () => ({ useSamSyncData: () => ({ retryLoad }) }));
vi.mock('../context/ToastContext', () => ({ useToast: () => ({ showToast }) }));
vi.mock('../auth/RoleContext', () => ({ useRole: () => ({ role: 'Admin' }) }));
vi.mock('../api/client', async (original) => ({ ...(await original<typeof import('../api/client')>()), apiJson }));

const { ApiError } = await import('../api/client');
const { BulkCheckboxCell, BulkEditBar } = await import('./BulkEditBar');

const rows = [
  { id: 'p1', name: 'One' },
  { id: 'p2', name: 'Two' },
  { id: 'p3', name: 'Three' },
];

function List() {
  const [selected, setSelected] = useState<Set<string>>(new Set());
  return (
    <>
      <BulkEditBar recordType="consultancy" noun="projects" shownIds={rows.map((r) => r.id)} selected={selected} onSelect={setSelected} />
      <table>
        <tbody>
          {rows.map((r) => (
            <tr key={r.id}>
              <BulkCheckboxCell id={r.id} label={r.name} selected={selected} onSelect={setSelected} />
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

describe('BulkEditBar', () => {
  let container: HTMLDivElement;
  let root: Root;
  const q = <T extends Element>(sel: string) => container.querySelector<T>(sel)!;
  const button = (text: string) => [...container.querySelectorAll('button')].find((b) => b.textContent?.startsWith(text))!;
  const click = (el: Element) => act(async () => (el as HTMLElement).click());
  const pick = (label: string, value: string) =>
    act(async () => {
      const select = q<HTMLSelectElement>(`select[aria-label="${label}"]`);
      Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value')!.set!.call(select, value);
      select.dispatchEvent(new Event('change', { bubbles: true }));
    });

  beforeEach(async () => {
    vi.clearAllMocks();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => root.render(<List />));
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('shows the fields only once rows are ticked, and select all ticks every shown row', async () => {
    expect(container.querySelector('select')).toBeNull();
    await click(q('input[aria-label="Select Two"]'));
    expect(container.textContent).toContain('1 selected');
    await click(q('.bulk-bar input[type="checkbox"]'));
    expect(container.textContent).toContain('3 selected');
    expect(button('Review changes').disabled).toBe(true);
  });

  it('confirms the count and the values, then sends them and refreshes the lists', async () => {
    apiJson.mockResolvedValue({ updated: 2 });
    await click(q('input[aria-label="Select One"]'));
    await click(q('input[aria-label="Select Three"]'));
    await pick('Status', 'Completed');
    await pick('Invoiced', 'Yes');
    await click(button('Review changes'));

    const dialog = q('[role="dialog"]');
    expect(dialog.textContent).toContain('Change 2 projects?');
    expect(dialog.textContent).toContain('Status: Completed');
    expect(apiJson).not.toHaveBeenCalled();
    await click(button('Change 2 projects'));

    expect(apiJson).toHaveBeenCalledWith('/bulk-update', 'Admin', {
      method: 'POST',
      body: { recordType: 'consultancy', ids: ['p1', 'p3'], changes: { status: 'Completed', invoiced: true } },
    });
    expect(showToast).toHaveBeenCalledWith('Updated 2 projects');
    expect(retryLoad).toHaveBeenCalled();
    expect(container.querySelector('[role="dialog"]')).toBeNull();
    expect(container.textContent).not.toContain('selected');
  });

  it('lists each record that failed and keeps the selection', async () => {
    apiJson.mockRejectedValue(
      new ApiError('Unprocessable', 422, { failures: [{ id: 'p2', name: 'Two', errors: ['Status must be one of: New.'] }] }),
    );
    await click(q('input[aria-label="Select Two"]'));
    await pick('Status', 'Completed');
    await click(button('Review changes'));
    expect(q('[role="dialog"]').textContent).toContain('Change 1 project?'); // singular for one (#425)
    await click(button('Change 1 project'));

    const alert = q('[role="alert"]');
    expect(alert.textContent).toContain('Nothing was saved: 1 of 1 project can');
    expect(alert.textContent).toContain('Two: Status must be one of: New.');
    expect(retryLoad).not.toHaveBeenCalled();
    expect(container.textContent).toContain('1 selected');
  });
});
