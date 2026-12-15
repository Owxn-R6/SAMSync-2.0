import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ALL_TEMPLATE_FIELD_GROUPS, SUS_CONFIG_GROUP, SIM_CONFIG_GROUP } from '../data/templateFieldGroups';
import { TemplateFieldsCard } from './TemplateFieldsCard';

(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;

describe('templateFieldGroups', () => {
  it('uses each template tag once', () => {
    const tags = ALL_TEMPLATE_FIELD_GROUPS.flatMap((g) => g.fields.map((f) => f.tag));
    expect(new Set(tags).size).toBe(tags.length);
    expect(tags.length).toBe(56);
  });
});

describe('TemplateFieldsCard', () => {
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

  it('stores toggles as the text the PDF prints', () => {
    const onChange = vi.fn();
    act(() => {
      root.render(<TemplateFieldsCard group={SUS_CONFIG_GROUP} values={{}} disabled={false} onChange={onChange} />);
    });

    const box = container.querySelector<HTMLInputElement>('#tf-Document_UseOfflineMode')!;
    act(() => box.click());
    expect(onChange).toHaveBeenLastCalledWith({ Document_UseOfflineMode: 'Enabled' });
  });

  it('shows saved values and removes a field when it is cleared', () => {
    const onChange = vi.fn();
    act(() => {
      root.render(
        <TemplateFieldsCard
          group={SIM_CONFIG_GROUP}
          values={{ Document_SIMVersion: '6.3', Document_Domain: 'CONTOSO' }}
          disabled={false}
          onChange={onChange}
        />,
      );
    });

    const version = container.querySelector<HTMLInputElement>('#tf-Document_SIMVersion')!;
    expect(version.value).toBe('6.3');

    // React tracks the value, so set it through the native setter before firing input.
    const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!;
    act(() => {
      setter.call(version, '');
      version.dispatchEvent(new Event('input', { bubbles: true }));
    });
    expect(onChange).toHaveBeenLastCalledWith({ Document_Domain: 'CONTOSO' });
  });

  it('disables every input when the user cannot edit', () => {
    act(() => {
      root.render(<TemplateFieldsCard group={SIM_CONFIG_GROUP} values={{}} disabled onChange={() => {}} />);
    });
    const inputs = container.querySelectorAll<HTMLInputElement | HTMLSelectElement>('input, select');
    expect(inputs.length).toBe(SIM_CONFIG_GROUP.fields.length);
    inputs.forEach((el) => expect(el.disabled).toBe(true));
  });
});
