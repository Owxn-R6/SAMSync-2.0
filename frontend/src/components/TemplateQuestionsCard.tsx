import React from 'react';
import type { CustomFieldDefinition } from '../types';
import { matchesShowWhen } from '../utils/showWhen';
import { Combobox } from './Combobox';

type Answers = Record<string, string | string[]>;

interface TemplateQuestionsCardProps {
  questions: CustomFieldDefinition[];
  values: Answers | undefined;
  disabled: boolean;
  onChange: (next: Answers) => void;
}

const MAX_TEXT = 2000;
const MAX_NUMBER = 999;

const numberError = (value: string) =>
  value !== '' && !(Number(value) >= 0 && Number(value) <= MAX_NUMBER)
    ? `Enter a number from 0 to ${MAX_NUMBER}.`
    : null;

/** A template's guided questions. Answers switch its sections and rows on and off and fill its text. */
export const TemplateQuestionsCard: React.FC<TemplateQuestionsCardProps> = ({ questions, values, disabled, onChange }) => {
  const current = values ?? {};

  // Empty answers are removed, so the template's rules see the question as unanswered.
  const set = (key: string, value: string | string[]) => {
    const next = { ...current };
    if (value.length === 0) {
      delete next[key];
    } else {
      next[key] = value;
    }
    onChange(next);
  };

  return (
    <div className="card">
      <div className="card-header">
        <h3>Questions</h3>
      </div>
      <div className="card-body">
        <p className="text-muted" style={{ marginTop: 0 }}>
          Your answers decide what the document includes. Save before previewing.
        </p>
        <div className="form-grid">
          {questions.map((q) => {
            const id = `q-${q.key}`;
            // Days are never optional on a SOW, also in templates saved before they were marked required.
            const required = q.required || q.key.startsWith('days_');
            const label = `${q.label || q.key}${required ? ' *' : ''}`;
            const raw = current[q.key];
            const list = Array.isArray(raw) ? raw : raw ? [raw] : [];
            const text = list.join(', ');
            const type = q.fieldType.toLowerCase();
            const error = type === 'number' ? numberError(text) : null;

            // A bad value stays on screen even when its question no longer applies, so it can be fixed before saving.
            if (!matchesShowWhen(q.showWhen, current) && !error) return null;

            if (type === 'multiselect') {
              return (
                <fieldset key={q.key} className="form-group full" disabled={disabled} style={{ border: 0, padding: 0, margin: 0 }}>
                  <legend style={{ fontSize: 12.5, fontWeight: 600, marginBottom: 6 }}>{label}</legend>
                  <div className="toggle-grid">
                    {(q.options ?? []).map((option) => (
                      <label key={option} className="toggle-item">
                        <span>{option}</span>
                        <input
                          type="checkbox"
                          checked={list.includes(option)}
                          onChange={(e) =>
                            set(
                              q.key,
                              // Kept in the options' order, which is the order the document prints.
                              (q.options ?? []).filter((o) => (o === option ? e.target.checked : list.includes(o))),
                            )
                          }
                        />
                      </label>
                    ))}
                  </div>
                </fieldset>
              );
            }

            const options = type === 'yesno' ? ['Yes', 'No'] : type === 'select' ? q.options ?? [] : null;
            const shared = {
              id,
              disabled,
              value: text,
              onChange: (e: { target: { value: string } }) =>
                set(q.key, e.target.value),
            };

            return (
              <div key={q.key} className={type === 'textarea' ? 'form-group full' : 'form-group'}>
                <label htmlFor={id}>{label}</label>
                {options ? (
                  <Combobox {...shared} className="select">
                    <option value="">Not set</option>
                    {options.map((o) => (
                      <option key={o} value={o}>
                        {o}
                      </option>
                    ))}
                  </Combobox>
                ) : type === 'textarea' ? (
                  <textarea {...shared} className="textarea" rows={3} maxLength={MAX_TEXT} />
                ) : (
                  <input
                    {...shared}
                    className="input"
                    type={type === 'number' || type === 'date' ? type : 'text'}
                    maxLength={MAX_TEXT}
                    min={type === 'number' ? 0 : undefined}
                    max={type === 'number' ? MAX_NUMBER : undefined}
                    step={type === 'number' ? 0.5 : undefined}
                    placeholder={q.defaultValue ? `Default: ${q.defaultValue}` : undefined}
                    aria-invalid={error ? true : undefined}
                    aria-describedby={error ? `${id}-error` : undefined}
                  />
                )}
                {required && !text && !q.defaultValue && <span className="badge badge-amber">Required before issue</span>}
                {error && (
                  <span id={`${id}-error`} role="alert" className="badge badge-red">
                    {error}
                  </span>
                )}
              </div>
            );
          })}
        </div>
      </div>
    </div>
  );
};
