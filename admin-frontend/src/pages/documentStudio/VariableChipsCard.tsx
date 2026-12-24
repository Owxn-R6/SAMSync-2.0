import React from 'react';
import { Sparkles } from 'lucide-react';
import { DocumentVariableCatalog } from '../../types';
import { VariablePicker } from './useVariablePicker';
import { Combobox } from '../../components/Combobox';

interface VariableChipsCardProps {
  variables: DocumentVariableCatalog | null;
  picker: VariablePicker;
}

/** Click-to-insert variable chips drawer. */
export const VariableChipsCard: React.FC<VariableChipsCardProps> = ({ variables, picker }) => {
  const {
    activeFieldLabel,
    varSearch,
    setVarSearch,
    varCategory,
    setVarCategory,
    variableCategories,
    filteredVariables,
    handleInsertVariableChip,
  } = picker;
  return (
    <div className="card">
      <div className="card-header">
        <div>
          <h2 className="card-title">
            <Sparkles size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
            Variable Chips ({variables?.allLegacyFieldTags.length ?? 0} Legacy Tags + Dot-Paths)
          </h2>
          <div style={{ fontSize: 11.5, color: 'var(--muted)', marginTop: 2 }}>
            Target field: <span className="mono">{activeFieldLabel}</span> — click any chip to insert{' '}
            <code>{'{{variable}}'}</code>
          </div>
        </div>
      </div>
      <div style={{ display: 'flex', gap: 8, marginBottom: 8, flexWrap: 'wrap' }}>
        <div style={{ flex: 1, minWidth: 180 }}>
          <input aria-label="Filter variables (e.g. Customer_Name, SLM_, orbit.)"
            type="text"
            placeholder="Filter variables (e.g. Customer_Name, SLM_, orbit.)"
            value={varSearch}
            onChange={(e) => setVarSearch(e.target.value)}
          />
        </div>
        <Combobox aria-label="Variable category"
          value={varCategory}
          onChange={(e) => setVarCategory(e.target.value)}
          style={{ width: 170 }}
        >
          {variableCategories.map((cat) => (
            <option key={cat} value={cat}>
              {cat}
            </option>
          ))}
        </Combobox>
      </div>
      <div className="doc-var-chips">
        {filteredVariables.map((v) => (
          <button
            key={v.key}
            type="button"
            className="doc-var-chip"
            title={`${v.description}${v.legacyAliases.length ? ` | Legacy: ${v.legacyAliases.join(', ')}` : ''}`}
            onClick={() => handleInsertVariableChip(v.key)}
          >
            {`{{${v.key}}}`}
          </button>
        ))}
        {filteredVariables.length === 0 && (
          <span style={{ fontSize: 12, color: 'var(--muted)' }}>No matching variables.</span>
        )}
      </div>
    </div>
  );
};
