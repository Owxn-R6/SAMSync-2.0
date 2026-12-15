import { describe, expect, it } from 'vitest';
import { passwordProblem } from './passwordRules';

// Same cases as backend/SamSync.Api.Tests/PasswordRulesTests.cs, so the browser and the server agree.
// (The name/email check only happens on the server.)
describe('passwordProblem', () => {
  it.each(['Blue-Kettle-42', 'Correct£Horse9battery', 'Ünïcode-Pässword1'])('accepts %s', (password) => {
    expect(passwordProblem(password)).toBe('');
  });

  it.each([
    ['Sh0rt!pass', 'at least 12 characters'],
    ['all-lower-case-1', 'a capital letter'],
    ['ALL-UPPER-CASE-1', 'a small letter'],
    ['No-Numbers-Here!', 'a number'],
    ['NoSpecials12345', 'a special character'],
    ['Spaces Dont Count 1', 'a special character'],
  ])('says %s is missing %s', (password, expected) => {
    expect(passwordProblem(password)).toContain(expected);
  });

  it('lists several missing kinds together', () => {
    expect(passwordProblem('abc')).toBe(
      'Your password needs at least 12 characters, a capital letter, a number and a special character (like ! ? # or £).',
    );
  });

  it('refuses passwords over 128 characters', () => {
    expect(passwordProblem(`Aa1!${'x'.repeat(125)}`)).toBe("Your password can't be longer than 128 characters.");
  });
});
