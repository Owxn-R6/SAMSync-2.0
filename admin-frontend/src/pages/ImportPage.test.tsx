import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { adminApi } from '../api/adminApi';
import { describeChanges, mappingForHeaders, unmappedColumns } from '../utils/importRows';
import { ImportPage } from './ImportPage';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('../api/adminApi', async (importOriginal) => ({
  ...(await importOriginal<typeof import('../api/adminApi')>()),
  adminApi: { get: vi.fn(), post: vi.fn(), put: vi.fn(), postFormData: vi.fn() },
}));

const fields = [
  { key: 'name', label: 'Name' },
  { key: 'accountManager', label: 'Account manager' },
];

describe('ImportPage helpers', () => {
  it('keeps only the saved columns this file has', () => {
    expect(mappingForHeaders({ Name: 'name', Gone: 'accountManager' }, ['Name', 'Other'])).toEqual({ Name: 'name' });
  });

  it('lists the columns no field takes', () => {
    expect(unmappedColumns(['Name', '(Do Not Modify) Row Checksum', '', 'Owner'], { Name: 'name' })).toEqual(['(Do Not Modify) Row Checksum', 'Owner']);
  });

  it('describes changes with field labels and leaves out hidden fields', () => {
    expect(
      describeChanges({ name: { from: 'A', to: 'B' }, accountManagerSetLocallyAt: { from: null, to: 'x' }, accountManager: { from: null, to: 'Pat' } }, fields)
    ).toBe('Name: A → B; Account manager: (empty) → Pat');
  });
});

describe('ImportPage', () => {
  it('shows cell text as text, and only lets a dry run with no errors be imported', async () => {
    vi.mocked(adminApi.get).mockResolvedValue({
      maxFileBytes: 5_000_000,
      maxRows: 5000,
      types: [{ key: 'customers', label: 'Customers', fields }],
      mappings: {},
      batches: [],
    } as never);
    vi.mocked(adminApi.postFormData).mockResolvedValue({
      headers: ['Name'],
      mapping: { Name: 'name' },
      counts: { create: 1, update: 0, skip: 0, error: 1 },
      rows: [
        { row: 2, action: 'create', key: '<b>bold</b>', errors: [], changes: { name: { from: null, to: '<b>bold</b>' } } },
        { row: 3, action: 'error', key: '', errors: ['Customer name is required.'], changes: {} },
      ],
      newListValues: ['Managed service type: Gold'],
    } as never);
    const el = document.createElement('div');
    const root = createRoot(el);
    await act(async () => root.render(<ImportPage onToast={() => undefined} />));

    const input = el.querySelector('input[type=file]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [new File(['Name\n'], 'x.csv')] });
    await act(async () => input.dispatchEvent(new Event('change', { bubbles: true })));
    const button = (label: string) => [...el.querySelectorAll('button')].find((b) => b.textContent === label) as HTMLButtonElement;
    await act(async () => button('Check file').click());

    expect(el.querySelector('b')).toBeNull();
    expect(el.textContent).toContain('<b>bold</b>');
    expect(el.textContent).toContain('Customer name is required.');
    expect(button('Import').disabled).toBe(true);
    expect(el.textContent).toContain('Every column is imported.');
    expect(el.textContent).toContain('New dropdown list values, added when you import: Managed service type: Gold');   // issue #488
    act(() => root.unmount());
  });
});
