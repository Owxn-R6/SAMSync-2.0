import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ShortcutHelp } from '../components/ShortcutHelp';
import { installDialogFocus } from '../utils/dialogFocus';
import { setSingleKeys, singleKeysOn, useKeyShortcuts } from './useKeyShortcuts';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

const go = vi.fn();
const help = vi.fn();
let allowed = false;
const Probe = () => {
  useKeyShortcuts(() => allowed, go, help);
  return null;
};

describe('keyboard shortcuts (#674)', () => {
  let root: Root;
  let box: HTMLDivElement;

  beforeEach(() => {
    localStorage.clear();
    go.mockClear();
    help.mockClear();
    allowed = false;
    box = document.createElement('div');
    document.body.appendChild(box);
    root = createRoot(box);
    act(() => root.render(<Probe />));
  });
  afterEach(() => {
    act(() => root.unmount());
    document.body.innerHTML = '';
    vi.useRealTimers();
  });

  const press = (key: string, target: Element = document.body, more: KeyboardEventInit = {}) =>
    act(() => void target.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...more })));
  const add = (html: string) => {
    document.body.insertAdjacentHTML('beforeend', html);
    return document.body.lastElementChild!;
  };

  it('jumps with G then a letter, and opens help with ?', () => {
    press('g');
    press('c');
    expect(go).toHaveBeenCalledWith('/accounts');
    press('?', document.body, { shiftKey: true });
    expect(help).toHaveBeenCalledOnce();
  });

  it('gives up on the sequence after 1.5 seconds or another key', () => {
    vi.useFakeTimers();
    press('g');
    vi.advanceTimersByTime(1501);
    press('c');
    press('g');
    press('x');
    press('c');
    press('c');
    expect(go).not.toHaveBeenCalled();
    press('g');
    vi.advanceTimersByTime(1400);
    press('h');
    expect(go).toHaveBeenCalledWith('/');
  });

  it.each(['<input>', '<textarea></textarea>', '<select></select>', '<div contenteditable="true"></div>', '<button role="combobox"></button>'])(
    'ignores keys typed in %s',
    (html) => {
      const field = add(html);
      press('?', field);
      press('g', field);
      press('c', field);
      expect(go).not.toHaveBeenCalled();
      expect(help).not.toHaveBeenCalled();
    }
  );

  it('ignores keys while a dialog is open, and with Ctrl or Cmd', () => {
    press('g', document.body, { ctrlKey: true });
    press('c');
    add('<div role="dialog"></div>');
    press('g');
    press('c');
    press('?');
    expect(go).not.toHaveBeenCalled();
    expect(help).not.toHaveBeenCalled();
  });

  it('only jumps to a page the role is offered', () => {
    press('g');
    press('m');
    expect(go).not.toHaveBeenCalled();
    allowed = true;
    press('g');
    press('m');
    expect(go).toHaveBeenCalledWith('/mappings');
  });

  it('does nothing when single-key shortcuts are off', () => {
    setSingleKeys(false);
    press('?');
    press('g');
    press('c');
    expect(go).not.toHaveBeenCalled();
    expect(help).not.toHaveBeenCalled();
  });

  it('help: searches, switches off, traps focus, closes on Escape and gives focus back', async () => {
    const uninstall = installDialogFocus();
    const opener = add('<button>open</button>') as HTMLButtonElement;
    opener.focus();
    const host = add('<div></div>');
    const dialog = createRoot(host);
    const close = vi.fn(() => dialog.render(null));
    await act(async () => dialog.render(<ShortcutHelp pages={[{ letter: 'c', label: 'Customers' }]} onClose={close} />));
    const search = host.querySelector('input')!;
    expect(document.activeElement).toBe(search);
    act(() => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(search, 'customers');
      search.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect([...host.querySelectorAll('li .kbd')].map((k) => k.textContent)).toEqual(['G then C']);
    const toggle = host.querySelector<HTMLButtonElement>('[role="switch"]')!;
    act(() => toggle.click());
    expect(singleKeysOn()).toBe(false);
    expect(toggle.getAttribute('aria-checked')).toBe('false');
    toggle.focus();
    press('Tab', toggle);
    expect(document.activeElement).toBe(host.querySelector('[aria-label="Close"]'));
    await act(async () => void press('Escape', search));
    expect(close).toHaveBeenCalled();
    expect(document.activeElement).toBe(opener);
    act(() => dialog.unmount());
    uninstall();
  });
});
