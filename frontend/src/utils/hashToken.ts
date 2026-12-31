// A one-time token sent in the #fragment, so it never reaches a server log or a proxy. Read once, then taken out of the address bar.
export function takeHashToken(name: string): string {
  const token = new URLSearchParams(window.location.hash.slice(1)).get(name) ?? '';
  if (window.location.hash) window.history.replaceState(null, '', window.location.pathname);
  return token;
}
