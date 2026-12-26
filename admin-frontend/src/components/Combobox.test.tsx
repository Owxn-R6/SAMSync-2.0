import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { configure } from '@testing-library/dom';
import userEvent from '@testing-library/user-event';
import { Combobox } from './Combobox';
import { chooseOption } from './chooseOption';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
// user-event fires real key, input and pointer events; act() makes React apply each one before the next
configure({
  eventWrapper: (cb) => {
    let result: unknown;
    act(() => {
      result = cb();
    });
    return result;
  },
});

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

  function Fruit({ free = false, required = false, filtered = false }: { free?: boolean; required?: boolean; filtered?: boolean }) {
    const [value, setValue] = useState('');
    return (
      <form>
        <Combobox
          aria-label="Fruit"
          value={value}
          allowFreeText={free}
          filtered={filtered}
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

  // Issue #534: clicking puts the caret after the shown label, so typing used to search for "Not setap" and find nothing
  describe('typing by hand (issue #534)', () => {
    it('opens the list and filters as you type, after a click', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit />));
      await user.click(field());
      await user.keyboard('ap');
      expect(field().getAttribute('aria-expanded')).toBe('true');
      expect(field().value).toBe('ap');
      expect(shown()).toEqual(['Apple', 'Grape']);
    });

    it('opens the list when typing straight after tabbing in', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit />));
      await user.tab();
      await user.keyboard('ban');
      expect(field().getAttribute('aria-expanded')).toBe('true');
      expect(shown()).toEqual(['Banana']);
    });

    it('picks with the arrow keys and Enter, and Escape closes', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit />));
      await user.type(field(), 'a');
      expect(shown()).toEqual(['Apple', 'Banana', 'Grape']);
      await user.keyboard('{ArrowDown}{Enter}');
      expect(changed).toHaveBeenLastCalledWith('ba');
      expect(field().value).toBe('Banana');
      expect(field().getAttribute('aria-expanded')).toBe('false');
      // Focus stays in the field after a pick, with the caret after "Banana": typing must search, not append
      await user.keyboard('gr');
      expect(field().value).toBe('gr');
      expect(shown()).toEqual(['Grape']);
      await user.keyboard('{Escape}');
      expect(field().getAttribute('aria-expanded')).toBe('false');
      expect(field().value).toBe('Banana');
      expect(changed).toHaveBeenCalledTimes(1);
    });

    it('backspace starts a fresh search instead of editing the label', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit />));
      await user.click(field());
      await user.keyboard('{Backspace}');
      expect(field().value).toBe('');
      expect(shown()).toHaveLength(5);
    });

    it('replaces the label when typing after a second click moved the caret into it', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit />));
      await user.click(field());
      await user.pointer({ target: field(), offset: 3, keys: '[MouseLeft]' });
      await user.keyboard('gra');
      expect(field().value).toBe('gra');
      expect(shown()).toEqual(['Grape']);
      await user.keyboard('{Enter}');
      expect(changed).toHaveBeenLastCalledWith('gr');
    });

    it('with filtered on, shows the options as given while typing', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit filtered />));
      await user.type(field(), 'zz');
      expect(field().getAttribute('aria-expanded')).toBe('true');
      expect(shown()).toHaveLength(5);
    });

    it('keeps typed free text, and edits it where the caret is', async () => {
      const user = userEvent.setup();
      act(() => root.render(<Fruit free />));
      await user.type(field(), 'Kiwi');
      expect(changed).toHaveBeenLastCalledWith('Kiwi');
      await user.keyboard('{ArrowLeft}{ArrowLeft}{ArrowLeft}{ArrowLeft}s');
      expect(changed).toHaveBeenLastCalledWith('sKiwi');
      await user.tab();
      expect(field().value).toBe('sKiwi');
    });
  });

  describe('viewport positioning and clipping (issue #599)', () => {
    it('positions the list fixed below the field when there is room below', () => {
      const origH = window.innerHeight;
      const origW = window.innerWidth;
      Object.defineProperty(window, 'innerHeight', { configurable: true, value: 800 });
      Object.defineProperty(window, 'innerWidth', { configurable: true, value: 1200 });
      try {
        act(() => root.render(<Fruit />));
        const box = container.querySelector<HTMLElement>('.combobox')!;
        vi.spyOn(box, 'getBoundingClientRect').mockReturnValue({
          top: 100, bottom: 136, left: 200, right: 380, width: 180, height: 36, x: 200, y: 100, toJSON: () => ({}),
        });
        act(() => field().click());
        const list = container.querySelector<HTMLUListElement>('[role="listbox"]')!;
        expect(list.style.position).toBe('fixed');
        expect(list.style.top).toBe('140px');
        expect(list.style.bottom).toBe('auto');
        expect(list.style.left).toBe('200px');
        expect(list.style.minWidth).toBe('180px');
        expect(list.style.maxHeight).toBe('260px');
      } finally {
        Object.defineProperty(window, 'innerHeight', { configurable: true, value: origH });
        Object.defineProperty(window, 'innerWidth', { configurable: true, value: origW });
      }
    });

    it('flips the list above the field and clamps maxHeight near the bottom edge', () => {
      const origH = window.innerHeight;
      const origW = window.innerWidth;
      Object.defineProperty(window, 'innerHeight', { configurable: true, value: 500 });
      Object.defineProperty(window, 'innerWidth', { configurable: true, value: 400 });
      try {
        act(() => root.render(<Fruit />));
        const box = container.querySelector<HTMLElement>('.combobox')!;
        vi.spyOn(box, 'getBoundingClientRect').mockReturnValue({
          top: 420, bottom: 456, left: 320, right: 500, width: 180, height: 36, x: 320, y: 420, toJSON: () => ({}),
        });
        act(() => field().click());
        const list = container.querySelector<HTMLUListElement>('[role="listbox"]')!;
        expect(list.style.position).toBe('fixed');
        expect(list.style.top).toBe('auto');
        expect(list.style.bottom).toBe('84px');
        expect(list.style.maxHeight).toBe('260px');
        expect(list.style.left).toBe('212px');
      } finally {
        Object.defineProperty(window, 'innerHeight', { configurable: true, value: origH });
        Object.defineProperty(window, 'innerWidth', { configurable: true, value: origW });
      }
    });

    it('reaches every option with keyboard navigation in a long list', () => {
      const items = Array.from({ length: 12 }, (_, i) => `Cadence ${i + 1}`);
      act(() =>
        root.render(
          <Combobox aria-label="Cadence" value="Cadence 1" onChange={(e) => changed(e.target.value)}>
            {items.map((label) => (
              <option key={label} value={label}>{label}</option>
            ))}
          </Combobox>
        )
      );
      act(() => field().click());
      for (let i = 1; i < items.length; i++) key('ArrowDown');
      const activeId = field().getAttribute('aria-activedescendant')!;
      expect(document.getElementById(activeId)?.textContent).toBe('Cadence 12');
      key('Home');
      expect(document.getElementById(field().getAttribute('aria-activedescendant')!)?.textContent).toBe('Cadence 1');
      key('End');
      expect(document.getElementById(field().getAttribute('aria-activedescendant')!)?.textContent).toBe('Cadence 12');
      key('Enter');
      expect(changed).toHaveBeenLastCalledWith('Cadence 12');
    });
  });
});
