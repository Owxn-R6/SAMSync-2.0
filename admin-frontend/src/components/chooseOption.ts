// Test helper for Combobox (issue #490). KEEP IN STEP with the other app's copy.
/** For tests: opens the combobox and chooses the option with this value. Wrap the call in act(). */
export function chooseOption(el: Element, value: string): void {
  const box = el.closest('.combobox') ?? el;
  const field = box.querySelector<HTMLInputElement>('input[role="combobox"]')!;
  field.focus();
  if (field.getAttribute('aria-expanded') !== 'true') field.click();
  const option = box.querySelector<HTMLElement>(`[role="option"][data-value="${CSS.escape(value)}"]`);
  if (!option) throw new Error(`No option with value "${value}"`);
  option.click();
}

const boxOf = (el: Element) => el.closest('.combobox') ?? el;

/** For tests: the values of every option, in order, like [...select.options].map((o) => o.value). */
export const optionValues = (el: Element): string[] =>
  [...boxOf(el).querySelectorAll<HTMLElement>('[role="option"]')].map((o) => o.dataset.value ?? '');

/** For tests: the chosen option's value, like select.value ('' when none is chosen). */
export const chosenValue = (el: Element): string =>
  boxOf(el).querySelector<HTMLElement>('[role="option"][aria-selected="true"]')?.dataset.value ?? '';
