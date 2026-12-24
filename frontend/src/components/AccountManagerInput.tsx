import { useEffect, useId, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { suggestAccountManagers } from '../data/accountManagers';

interface Props {
  id?: string;
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  placeholder?: string;
  'aria-label'?: string;
}

/** Issue #489: Account Manager as a type-ahead of the names already in use, close matches included. Any new name is allowed. */
export function AccountManagerInput({ id, value, onChange, disabled, placeholder, 'aria-label': ariaLabel }: Props) {
  const { role } = useRole();
  const listId = useId();
  const [names, setNames] = useState<string[]>([]);
  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<string[]>('/accounts/account-managers', role, [])
      .then((res) => !cancelled && setNames(res.data))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [role]);
  const suggestions = suggestAccountManagers(names, value);
  // shortcut: a datalist only shows suggestions containing the text; swap for <Combobox allowFreeText filtered> once #490 merges
  return (
    <>
      <input id={id} className="input" list={listId} autoComplete="off" disabled={disabled} placeholder={placeholder}
        aria-label={ariaLabel} value={value} onChange={(e) => onChange(e.target.value)} />
      <datalist id={listId}>
        {suggestions.map((n) => (
          <option key={n} value={n} />
        ))}
      </datalist>
    </>
  );
}
