import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { suggestAccountManagers } from '../data/accountManagers';
import { Combobox } from './Combobox';

interface Props {
  id?: string;
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  placeholder?: string;
  'aria-label'?: string;
  /** Where the names in use come from. ITXM Specialist works the same way (issue #535). */
  namesUrl?: string;
}

/** Issue #489: Account Manager as a type-ahead of the names already in use, close matches included. Any new name is allowed. */
export function AccountManagerInput({ id, value, onChange, disabled, placeholder, 'aria-label': ariaLabel, namesUrl = '/accounts/account-managers' }: Props) {
  const { role } = useRole();
  const [names, setNames] = useState<string[]>([]);
  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<string[]>(namesUrl, role, [])
      .then((res) => !cancelled && setNames(res.data))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [role, namesUrl]);
  const suggestions = suggestAccountManagers(names, value);
  return (
    <Combobox id={id} className="input" allowFreeText filtered disabled={disabled} placeholder={placeholder} aria-label={ariaLabel}
      value={value} onChange={(e) => onChange(e.target.value)}>
      {suggestions.map((n) => (
        <option key={n} value={n}>
          {n}
        </option>
      ))}
    </Combobox>
  );
}
