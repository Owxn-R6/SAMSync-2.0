// The password rules shared by SAMSync, the admin console and ORBIT, so people get the message before they press Save.
// The server checks again (and also that the password isn't the person's name or email).
// KEEP IN STEP with backend/SamSyncOrbit.SharedData/Auth/PasswordRules.cs
export const PASSWORD_HINT =
  "At least 12 characters, with a capital letter, a small letter, a number and a special character (like ! ? # or £). Don't use your name or email.";

/** Empty if the password passes, otherwise one sentence saying what's missing. */
export function passwordProblem(password: string): string {
  if (password.length > 128) return "Your password can't be longer than 128 characters.";
  const missing: string[] = [];
  if (password.length < 12) missing.push('at least 12 characters');
  if (!/\p{Lu}/u.test(password)) missing.push('a capital letter');
  if (!/\p{Ll}/u.test(password)) missing.push('a small letter');
  if (!/\p{Nd}/u.test(password)) missing.push('a number');
  if (!/[^\p{L}\p{Nd}\s]/u.test(password)) missing.push('a special character (like ! ? # or £)');
  if (missing.length === 0) return '';
  const list = missing.length === 1 ? missing[0] : `${missing.slice(0, -1).join(', ')} and ${missing[missing.length - 1]}`;
  return `Your password needs ${list}.`;
}
