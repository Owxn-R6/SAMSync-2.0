import { useSearchParams } from 'react-router-dom';

/** The open tab, kept in the address as ?tab= so it can be linked to. The first id is the default. */
export function useTabParam<T extends string>(ids: readonly T[]): [T, (id: T) => void] {
  const [query, setQuery] = useSearchParams();
  const asked = query.get('tab') as T;
  return [ids.includes(asked) ? asked : ids[0], (id) => setQuery(id === ids[0] ? {} : { tab: id })];
}
