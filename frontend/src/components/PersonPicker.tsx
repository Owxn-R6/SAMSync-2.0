// Issue #486: a person is picked from the users who can be assigned to, never typed. A name saved before people were
// users (it has no id) stays as its own choice until someone is picked instead.
import type { AppUser } from '../types';
import { Combobox } from './Combobox';

const KEPT = '__kept__'; // never a user id

const assignable = (u: AppUser) => u.isActive && u.isAssignable !== false;

interface Props {
  userId?: string | null;
  name?: string | null;
  users: AppUser[];
  /** Gets the user's id and name, or '' and '' for nobody. */
  onChange: (userId: string, name: string) => void;
  id?: string;
  className?: string;
  disabled?: boolean;
  emptyLabel?: string;
  'aria-label'?: string;
}

export function PersonPicker({ userId, name, users, onChange, id, className = 'select', disabled, emptyLabel = 'Not set', ...aria }: Props) {
  // Whoever is set now is shown even if they can no longer be assigned to
  const offered = users.filter((u) => u.id === userId || assignable(u)).sort((a, b) => a.fullName.localeCompare(b.fullName));
  const kept = !userId && !!name;
  return (
    <Combobox
      id={id}
      className={className}
      disabled={disabled}
      aria-label={aria['aria-label']}
      value={userId || (kept ? KEPT : '')}
      onChange={(e) => {
        if (e.target.value === KEPT) return;
        onChange(e.target.value, users.find((u) => u.id === e.target.value)?.fullName ?? '');
      }}
    >
      <option value="">{emptyLabel}</option>
      {kept && <option value={KEPT}>{`${name} (not a Sync user)`}</option>}
      {userId && !offered.some((u) => u.id === userId) && <option value={userId}>{name || 'Unknown user'}</option>}
      {offered.map((u) => (
        <option key={u.id} value={u.id}>
          {u.fullName}
        </option>
      ))}
    </Combobox>
  );
}
