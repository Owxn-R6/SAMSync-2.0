import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CustomFieldDefinition } from '../types';
import { TemplateQuestionsCard } from './TemplateQuestionsCard';
import { chosenValue, optionValues } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const q = (key: string, fieldType: string, options?: string[]): CustomFieldDefinition => ({
  key,
  label: key,
  fieldType,
  required: false,
  options,
  answer: true,
});

const QUESTIONS = [q('products', 'multiselect', ['A', 'B']), q('agents', 'yesno'), q('days', 'number')];

describe('TemplateQuestionsCard', () => {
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

  const render = (values: Record<string, string | string[]>, onChange = vi.fn()) => {
    act(() => {
      root.render(<TemplateQuestionsCard questions={QUESTIONS} values={values} disabled={false} onChange={onChange} />);
    });
    return onChange;
  };

  it('saves multiselect answers in option order and removes the key when empty', () => {
    const boxes = () => container.querySelectorAll<HTMLInputElement>('input[type=checkbox]');
    let onChange = render({ products: ['B'] });
    act(() => boxes()[0].click());
    expect(onChange).toHaveBeenLastCalledWith({ products: ['A', 'B'] });

    onChange = render({ products: ['B'], agents: 'Yes' });
    act(() => boxes()[1].click());
    expect(onChange).toHaveBeenLastCalledWith({ agents: 'Yes' });
  });

  it('asks a conditional question only when its rule matches', () => {
    const days: CustomFieldDefinition = {
      ...q('days_a', 'number'),
      showWhen: { all: [{ field: 'products', op: 'contains', value: 'a' }, { field: 'agents', op: 'equals', value: 'Yes' }] },
    };
    const shown = (values: Record<string, string | string[]>) => {
      act(() => {
        root.render(<TemplateQuestionsCard questions={[days]} values={values} disabled={false} onChange={vi.fn()} />);
      });
      return container.querySelector('#q-days_a') !== null;
    };

    expect(shown({})).toBe(false);
    expect(shown({ products: ['B'], agents: 'Yes' })).toBe(false);
    expect(shown({ products: ['A'] })).toBe(false);
    expect(shown({ products: ['A'], agents: 'Yes' })).toBe(true);
    // An invalid saved value is never hidden.
    expect(shown({ days_a: '-1' })).toBe(true);
  });

  it('offers Yes and No, and flags a number out of range', () => {
    render({ agents: 'No', days: '-2' });
    const select = container.querySelector('#q-agents')!;
    expect(optionValues(select)).toEqual(['', 'Yes', 'No']);
    expect(chosenValue(select)).toBe('No');
    expect(container.querySelector('#q-days')!.getAttribute('aria-invalid')).toBe('true');
    expect(container.querySelector('[role=alert]')!.textContent).toContain('0 to 999');
  });
});
