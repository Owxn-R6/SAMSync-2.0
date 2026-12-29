import React from 'react';
import { X } from 'lucide-react';
import { Condition, FieldDef, Group, isGroup, newCondition, OPERATORS } from '../utils/ruleBuilder';
import { Combobox } from './Combobox';

interface Props {
  group: Group;
  fields: FieldDef[];
  depth: number;
  onChange: (group: Group | null) => void;
}

export const ConditionGroup: React.FC<Props> = ({ group, fields, depth, onChange }) => {
  const set = (index: number, item: Condition | Group | null) => {
    const items = item ? group.items.map((x, i) => (i === index ? item : x)) : group.items.filter((_, i) => i !== index);
    onChange(items.length ? { ...group, items } : null);
  };
  const row = { display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center', marginBottom: 6 } as const;

  return (
    <div style={{ borderLeft: '2px solid var(--border-strong)', paddingLeft: 10, marginBottom: 6 }}>
      <div style={row}>
        <Combobox aria-label="Match" value={group.op} onChange={(e) => onChange({ ...group, op: e.target.value as Group['op'] })}>
          <option value="and">All of these (AND)</option>
          <option value="or">Any of these (OR)</option>
        </Combobox>
      </div>
      {group.items.map((item, i) => {
        if (isGroup(item)) {
          return <ConditionGroup key={i} group={item} fields={fields} depth={depth + 1} onChange={(g) => set(i, g)} />;
        }
        const def = fields.find((f) => f.key === item.field);
        const kind = def?.kind ?? 'text';
        return (
          <div key={i} style={row}>
            <Combobox
              aria-label="Field"
              value={item.field}
              onChange={(e) => {
                const next = fields.find((f) => f.key === e.target.value);
                if (next) set(i, newCondition(next));
              }}
            >
              {!def && <option value={item.field}>{item.field} (not available)</option>}
              {fields.map((f) => <option key={f.key} value={f.key}>{f.label}</option>)}
            </Combobox>
            <Combobox aria-label="Comparison" value={item.operator} onChange={(e) => set(i, { ...item, operator: e.target.value })}>
              {OPERATORS[kind].map(([value, label]) => <option key={value} value={value}>{label}</option>)}
            </Combobox>
            {kind === 'bool' ? (
              <Combobox aria-label="Value" value={String(item.value)} onChange={(e) => set(i, { ...item, value: e.target.value === 'true' })}>
                <option value="true">Yes</option>
                <option value="false">No</option>
              </Combobox>
            ) : def?.options && item.operator !== 'contains' ? (
              <Combobox aria-label="Value" value={String(item.value)} onChange={(e) => set(i, { ...item, value: e.target.value })}>
                {!def.options.includes(String(item.value)) && <option value={String(item.value)}>{String(item.value)}</option>}
                {def.options.map((o) => <option key={o} value={o}>{o === 'Account' ? 'Customer' : o}</option>)}
              </Combobox>
            ) : (
              <input
                aria-label="Value"
                required
                type={kind === 'number' ? 'number' : 'text'}
                value={String(item.value)}
                onChange={(e) => set(i, { ...item, value: kind === 'number' ? Number(e.target.value) : e.target.value })}
              />
            )}
            <button type="button" className="btn btn-sm" onClick={() => set(i, null)} aria-label="Remove condition"><X size={13} /></button>
          </div>
        );
      })}
      <div style={row}>
        <button type="button" className="btn btn-sm" onClick={() => onChange({ ...group, items: [...group.items, newCondition(fields[0])] })}>
          Add condition
        </button>
        {depth < 3 && (
          <button
            type="button"
            className="btn btn-sm"
            onClick={() => onChange({ ...group, items: [...group.items, { op: group.op === 'and' ? 'or' : 'and', items: [newCondition(fields[0])] }] })}
          >
            Add group
          </button>
        )}
      </div>
    </div>
  );
};
