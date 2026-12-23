import { act } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { DocumentBlock, DocumentVariableCatalog } from '../../types';
import { renderHook } from './renderHookForTest';
import { useVariablePicker } from './useVariablePicker';

const catalog = {
  variables: [
    { key: 'Customer_Name', category: 'Customer', description: 'Customer name', legacyAliases: ['CustName'] },
    { key: 'Device_Count', category: 'Devices', description: 'Contracted devices', legacyAliases: [] },
    ...Array.from({ length: 100 }, (_, i) => ({ key: `Bulk_${i}`, category: 'Bulk', description: '', legacyAliases: [] })),
  ],
  flags: [],
  collections: [],
  allLegacyFieldTags: [],
  allLegacySectionTags: [],
} as unknown as DocumentVariableCatalog;

function setup(currentBlock: DocumentBlock | null = null) {
  const onToast = vi.fn();
  const updateBlockAt = vi.fn();
  const view = renderHook(
    () => useVariablePicker(catalog, { currentBlock: currentBlock as DocumentBlock, updateBlockAt, selectedSectionIdx: 1, selectedBlockIdx: 2 }, onToast),
    undefined
  );
  return { ...view, onToast, updateBlockAt };
}

describe('useVariablePicker', () => {
  it('lists categories and caps the chip list at 80', () => {
    const { result } = setup();
    expect(result.current.variableCategories).toEqual(['All', 'Customer', 'Devices', 'Bulk']);
    expect(result.current.filteredVariables).toHaveLength(80);
  });

  it('filters by category and by key, description or legacy alias', () => {
    const { result } = setup();
    act(() => result.current.setVarCategory('Devices'));
    expect(result.current.filteredVariables.map((v) => v.key)).toEqual(['Device_Count']);
    act(() => result.current.setVarCategory('All'));
    act(() => result.current.setVarSearch('  custname '));
    expect(result.current.filteredVariables.map((v) => v.key)).toEqual(['Customer_Name']);
    act(() => result.current.setVarSearch('contracted'));
    expect(result.current.filteredVariables.map((v) => v.key)).toEqual(['Device_Count']);
  });

  it('inserts at the cursor of the last focused field', () => {
    const { result, onToast } = setup();
    const input = document.createElement('input');
    input.value = 'Hello world';
    document.body.appendChild(input);
    input.setSelectionRange(6, 6);
    const applyValue = vi.fn();
    act(() => result.current.registerEditableField('Title', applyValue)({ currentTarget: input } as never));
    expect(result.current.activeFieldLabel).toBe('Title');
    act(() => result.current.handleInsertVariableChip('Customer_Name'));
    expect(applyValue).toHaveBeenCalledWith('Hello {{Customer_Name}}world');
    expect(onToast).toHaveBeenCalledWith('Inserted {{Customer_Name}} into Title');
    input.remove();
  });

  it('falls back to appending to the selected narrative block', () => {
    const { result, updateBlockAt, onToast } = setup({ id: 'b', type: 'HeadingNarrative', bodyTemplate: 'Body' });
    act(() => result.current.handleInsertVariableChip('Device_Count'));
    expect(updateBlockAt).toHaveBeenCalledWith(1, 2, expect.any(Function));
    const updater = updateBlockAt.mock.calls[0][2] as (b: DocumentBlock) => DocumentBlock;
    expect(updater({ id: 'b', type: 'HeadingNarrative', bodyTemplate: 'Body' }).bodyTemplate).toBe('Body {{Device_Count}}');
    expect(updater({ id: 'b', type: 'HeadingNarrative' }).bodyTemplate).toBe('{{Device_Count}}');
    expect(onToast).toHaveBeenCalledWith('Appended {{Device_Count}} to narrative body');
  });
});
