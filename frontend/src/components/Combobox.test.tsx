import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Combobox } from './Combobox';
import { chooseOption } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('Combobox (issue #490)', () => {
  let container: HTMLDivElement;
  let root: Root;
  const changed = vi.fn();
  const field = () => container.querySelector<HTMLInputElement>('input[role="combobox"]')!;
  const shown = () => [...container.querySelectorAll('[role="option"]')].map((o) => o.textContent);
  const type = (text: string) =>
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(field(), text);
      field().dispatchEvent(new Event('input', { bubbles: true }));
    });
  const key = (k: string, init: KeyboardEventInit = {}) =>
    act(() => field().dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true, ...init })));

  function Fruit({ free = false, required = false }: { free?: boolean; required?: boolean }) {
    const [value, setValue] = useState('');
    return (
      <form>
        <Combobox
          aria-label="Fruit"
          value={value}
          allowFreeText={free}
          required={required}
          onChange={(e) => {
            changed(e.target.value);
            setValue(e.target.value);
          }}
        >
          <option value="">Not set</option>
          <optgroup label="Sweet">
            <option value="ap">Apple</option>
            <option value="ba">Banana</option>
          </optgroup>
          <option value="ch" disabled>
            Cherry
          </option>
          <option value="gr">Grape</option>
        </Combobox>
      </form>
    );
  }

  beforeEach(() => {
    changed.mockReset();
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(() => {
    act(() => root.unmount());
    container.remove();
  });

  it('follows the ARIA combobox pattern and shows the chosen label', () => {
    act(() => root.render(<Fruit />));
    expect(field().getAttribute('aria-expanded')).toBe('false');
    expect(field().getAttribute('aria-autocomplete')).toBe('list');
    expect(document.getElementById(field().getAttribute('aria-controls')!)!.getAttribute('role')).toBe('listbox');
    expect(field().value).toBe('Not set');
    act(() => field().click());
    expect(field().getAttribute('aria-expanded')).toBe('true');
    expect(container.querySelector('.combobox-group')!.textContent).toBe('Sweet');
  });

  it('filters as you type and picks with the keyboard', () => {
    act(() => root.render(<Fruit />));
    act(() => field().focus());
    type('an');
    expect(shown()).toEqual(['Banana']);
    expect(field().getAttribute('aria-activedescendant')).toBe(container.querySelector('[role="option"]')!.id);
    key('Enter');
    expect(changed).toHaveBeenLastCalledWith('ba');
    expect(field().value).toBe('Banana');
    expect(field().getAttribute('aria-expanded')).toBe('false');
  });

  it('skips disabled options with the arrow keys, and Escape keeps the old value', () => {
    act(() => root.render(<Fruit />));
    act(() => field().focus());
    key('ArrowDown'); // opens on the chosen option, Not set
    key('ArrowDown');
    key('ArrowDown');
    key('ArrowDown'); // past Cherry, which is disabled
    expect(document.getElementById(field().getAttribute('aria-activedescendant')!)!.textContent).toBe('Grape');
    key('Escape');
    expect(changed).not.toHaveBeenCalled();
    type('zz');
    expect(container.querySelector('.combobox-empty')!.textContent).toBe('No matches');
    act(() => field().blur());
    expect(field().value).toBe('Not set');
  });

  it('takes any text only when free text is allowed', () => {
    act(() => root.render(<Fruit free />));
    type('Kiwi');
    expect(changed).toHaveBeenLastCalledWith('Kiwi');
    act(() => field().blur());
    expect(field().value).toBe('Kiwi');
  });

  it('fails form validation while a required field is empty', () => {
    act(() => root.render(<Fruit required />));
    expect(container.querySelector('form')!.checkValidity()).toBe(false);
    act(() => chooseOption(field(), 'gr'));
    expect(container.querySelector('form')!.checkValidity()).toBe(true);
  });
});
