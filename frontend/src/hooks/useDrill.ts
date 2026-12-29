import { useEffect } from 'react';
import { useSearchParams } from 'react-router-dom';

/**
 * Issue #677: a number elsewhere links to a list as ?drill=1&mine=0|1. `apply` sets every filter of the list to what that
 * number counted, then the two are taken off the address so later changes aren't undone by coming back to it.
 */
export function useDrill(apply: (mine: boolean) => void) {
  const [params, setParams] = useSearchParams();
  const wanted = params.has('drill');
  useEffect(() => {
    if (!wanted) return;
    apply(params.get('mine') === '1');
    const next = new URLSearchParams(params);
    next.delete('drill');
    next.delete('mine');
    setParams(next, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per arrival by such a link
  }, [wanted]);
}
