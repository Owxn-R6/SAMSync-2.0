// OAuth authorization-code sign-in for a connection (auth mode OAuthAuthorizationCode).
// The platform sends the admin back to the console root with ?code=...&state=... (or ?error=...).

export const SIGN_IN_STORAGE_KEY = 'samsync.connectionSignIn';
export const AUTHORIZATION_CODE_AUTH_MODE = 'OAuthAuthorizationCode';

export interface PendingSignIn {
  connectionId: string;
  state: string;
}

export type SignInReturn =
  | { kind: 'code'; code: string; state: string }
  | { kind: 'error'; error: string; description: string | null };

/** Reads a sign-in return from the page's query string, or null when the page wasn't opened by one. */
export function readSignInReturn(search: string): SignInReturn | null {
  const params = new URLSearchParams(search);
  const code = params.get('code');
  const state = params.get('state');
  const error = params.get('error');
  if (code && state) return { kind: 'code', code, state };
  if (error && state) return { kind: 'error', error, description: params.get('error_description') };
  return null;
}

export function parsePendingSignIn(raw: string | null): PendingSignIn | null {
  if (!raw) return null;
  try {
    const value = JSON.parse(raw) as Partial<PendingSignIn>;
    return typeof value.connectionId === 'string' && typeof value.state === 'string'
      ? { connectionId: value.connectionId, state: value.state }
      : null;
  } catch {
    return null;
  }
}

/** True only when the returned state is the one this browser started: a sign-in started elsewhere is refused. */
export function stateMatches(pending: PendingSignIn | null, returned: string): boolean {
  return pending !== null && pending.state.length > 0 && pending.state === returned;
}
