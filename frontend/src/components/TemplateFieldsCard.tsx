import React from 'react';
import { TOGGLE_OFF, TOGGLE_ON, type TemplateFieldGroup } from '../data/templateFieldGroups';
import { Combobox } from './Combobox';

interface TemplateFieldsCardProps {
  group: TemplateFieldGroup;
  values: Record<string, string> | undefined;
  disabled: boolean;
  onChange: (next: Record<string, string>) => void;
}

/** Edits one group of template fields. Values are stored as the text the PDF prints. */
export const TemplateFieldsCard: React.FC<TemplateFieldsCardProps> = ({ group, values, disabled, onChange }) => {
  const current = values ?? {};

  const set = (tag: string, value: string) => {
    const next = { ...current };
    if (value === '') {
      delete next[tag];
    } else {
      next[tag] = value;
    }
    onChange(next);
  };

  return (
    <div className="card" style={{ marginTop: 16 }} data-testid={`template-fields-${group.id}`}>
      <div className="card-header">
        <h3>{group.title}</h3>
      </div>
      <div className="card-body">
        {group.description && <p className="text-muted" style={{ marginTop: 0 }}>{group.description}</p>}
        <div className="form-grid">
          {group.fields.map((field) => {
            const id = `tf-${field.tag}`;
            const value = current[field.tag] ?? '';

            if (field.kind === 'toggle') {
              return (
                <label key={field.tag} className="toggle-item" htmlFor={id}>
                  <span>{field.label}</span>
                  <input
                    id={id}
                    type="checkbox"
                    disabled={disabled}
                    checked={value === TOGGLE_ON}
                    onChange={(e) => set(field.tag, e.target.checked ? TOGGLE_ON : TOGGLE_OFF)}
                  />
                </label>
              );
            }

            if (field.kind === 'select') {
              return (
                <div key={field.tag} className="form-group">
                  <label htmlFor={id}>{field.label}</label>
                  <Combobox
                    id={id}
                    className="select"
                    disabled={disabled}
                    value={value}
                    onChange={(e) => set(field.tag, e.target.value)}
                  >
                    <option value="">Not set</option>
                    {(field.options ?? []).map((o) => (
                      <option key={o} value={o}>
                        {o}
                      </option>
                    ))}
                  </Combobox>
                </div>
              );
            }

            return (
              <div key={field.tag} className="form-group">
                <label htmlFor={id}>{field.label}</label>
                <input
                  id={id}
                  className="input"
                  type={field.kind === 'number' ? 'number' : 'text'}
                  min={field.kind === 'number' ? 0 : undefined}
                  disabled={disabled}
                  placeholder={field.placeholder}
                  value={value}
                  onChange={(e) => set(field.tag, e.target.value)}
                />
              </div>
            );
          })}
        </div>
      </div>
    </div>
  );
};

export default TemplateFieldsCard;
