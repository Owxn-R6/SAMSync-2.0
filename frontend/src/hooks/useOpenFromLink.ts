import { useEffect } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';

export interface OpenFromLink {
  /** What the link asks for, e.g. "contact" in ?new=contact. */
  what: string;
  /** The customer the form is for, from &account=. Empty when the link doesn't say. */
  accountId: string;
  /** A name to start the form with, from after the #. Browsers never send that part to a server, so a customer's name isn't logged. */
  name: string;
}

function nameFromHash(hash: string): string {
  try {
    return decodeURIComponent(hash.replace(/^#/, '')).trim().slice(0, 200);
  } catch {
    return '';
  }
}

/**
 * Opens a page's "new" form from a link, e.g. /accounts?new=1#Acme. ORBIT's search bar makes these links (syncUrl in ask-do.js).
 * It only opens the form: the person still checks it and saves it, and the API checks they're allowed.
 * ready: false until the page has what the form needs. The link is taken out of the address afterwards, so a refresh doesn't open it again.
 */
export function useOpenFromLink(ready: (link: OpenFromLink) => boolean, open: (link: OpenFromLink) => void): void {
  const [params] = useSearchParams();
  const { hash } = useLocation();
  const navigate = useNavigate();
  const link: OpenFromLink = { what: params.get('new') ?? '', accountId: params.get('account') ?? '', name: nameFromHash(hash) };
  const go = link.what !== '' && ready(link);

  useEffect(() => {
    if (!go) return;
    open(link);
    const rest = new URLSearchParams(params);
    rest.delete('new');
    rest.delete('account');
    navigate({ search: rest.toString() }, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once for each link, when the page is ready for it
  }, [go]);
}
