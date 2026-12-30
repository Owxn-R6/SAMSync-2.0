import { useSamSyncData } from '../context/SamSyncDataContext';
import { KEEP_OLD_NAME, personOptions, type WorkKind } from '../data/people';
import { Combobox } from './Combobox';

interface Props {
  /** Only people whose team does this kind of work are offered. */
  kind: WorkKind;
  id?: string;
  /** For a picker with no visible label, such as one in a table row. */
  ariaLabel?: string;
  userId?: string | null;
  /** The saved name: shown when it isn't someone who can be picked. */
  name?: string | null;
  disabled?: boolean;
  emptyLabel?: string;
  /** Has to be filled: once somebody is picked, the empty choice isn't offered. */
  required?: boolean;
  onChange: (userId: string, name: string) => void;
}

/** Issue #486: picks a person from Sync's users who can be assigned work, instead of typing a name. */
export function PersonPicker({ kind, id, ariaLabel, userId, name, disabled, emptyLabel = 'Not assigned', required, onChange }: Props) {
  const { users } = useSamSyncData();
  const options = personOptions(users, kind, userId, name);
  return (
    <Combobox
      id={id}
      aria-label={ariaLabel}
      className="select"
      disabled={disabled}
      required={required}
      value={userId || (name?.trim() ? KEEP_OLD_NAME : '')}
      onChange={(e) => {
        if (e.target.value === KEEP_OLD_NAME) return;
        onChange(e.target.value, users.find((u) => u.id === e.target.value)?.fullName ?? '');
      }}
    >
      {!(required && userId) && <option value="">{emptyLabel}</option>}
      {options.map((o) => (
        <option key={o.value} value={o.value}>
          {o.label}
        </option>
      ))}
    </Combobox>
  );
}
