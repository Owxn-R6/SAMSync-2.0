import { describe, expect, it } from 'vitest';
import { parsePendingSignIn, readSignInReturn, stateMatches } from './oauthSignIn';

describe('readSignInReturn', () => {
  it('reads a code and state', () => {
    expect(readSignInReturn('?code=abc&state=s1')).toEqual({ kind: 'code', code: 'abc', state: 's1' });
  });

  it('reads a refused sign-in', () => {
    expect(readSignInReturn('?error=access_denied&error_description=nope&state=s1')).toEqual({
      kind: 'error',
      error: 'access_denied',
      description: 'nope',
    });
  });

  it('ignores a page with no sign-in in it', () => {
    expect(readSignInReturn('')).toBeNull();
    expect(readSignInReturn('?code=abc')).toBeNull();
    expect(readSignInReturn('?tab=connections')).toBeNull();
  });
});

describe('stateMatches', () => {
  it('accepts only the state this browser started', () => {
    const pending = parsePendingSignIn(JSON.stringify({ connectionId: 'c1', state: 's1' }));
    expect(stateMatches(pending, 's1')).toBe(true);
    expect(stateMatches(pending, 's2')).toBe(false);
  });

  it('refuses when nothing was started here', () => {
    expect(stateMatches(parsePendingSignIn(null), 's1')).toBe(false);
    expect(stateMatches(parsePendingSignIn('not json'), 's1')).toBe(false);
  });
});
