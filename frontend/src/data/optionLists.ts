import { useEffect, useState } from 'react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { BILLING_SCHEDULES, MANAGED_SERVICE_TYPES } from './accountFieldOptions';
import { ACTIVITY_TYPES } from './activities';

/** Issue #488: the dropdown lists admins edit in the admin console (OptionLists on the server). */
export type OptionListName = 'ManagedServiceType' | 'BillingSchedule' | 'ActivityType';
export type OptionListValues = Record<OptionListName, readonly string[]>;

/** The starting values, shown until the server answers or when it can't. */
export const STARTING_LISTS: OptionListValues = {
  ManagedServiceType: MANAGED_SERVICE_TYPES,
  BillingSchedule: BILLING_SCHEDULES,
  ActivityType: ACTIVITY_TYPES,
};

let loaded: Promise<OptionListValues> | null = null;

/** Read once per page load; an admin's change shows after a reload. */
export function useOptionLists(): OptionListValues {
  const { role } = useRole();
  const [lists, setLists] = useState<OptionListValues>(STARTING_LISTS);
  useEffect(() => {
    let live = true;
    loaded ??= fetchWithFallback<Partial<OptionListValues>>('/option-lists', role, {}).then((res) => {
      if (!res.fromApi) loaded = null;
      return { ...STARTING_LISTS, ...res.data };
    });
    void loaded.then((l) => live && setLists(l));
    return () => {
      live = false;
    };
  }, [role]);
  return lists;
}
