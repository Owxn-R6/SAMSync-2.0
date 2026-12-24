import React, { useState } from 'react';
import { KeyRound, LogIn } from 'lucide-react';
import { SamSyncLogo } from '../components/SamSyncLogo';
import { PASSWORD_HINT, passwordProblem } from '../auth/passwordRules';
import { CSRF_HEADER, fetchWithTimeout } from '../api/client';

// Issue #148: the page a set-your-password or reset link opens. The token is in the address's #fragment, so it never
// reaches a server log; it's read once and taken out of the address bar and history straight away.
function takeToken(): string {
  const token = new URLSearchParams(window.location.hash.slice(1)).get('token') ?? '';
  if (window.location.hash) window.history.replaceState(null, '', window.location.pathname);
  return token;
}

export const SetPasswordPage: React.FC = () => {
  const [token] = useState(takeToken);
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [error, setError] = useState<string | null>(token ? null : 'This link is incomplete. Open it again from the email, or ask for a new one.');
  const [done, setDone] = useState(false);
  const [submitting, setSubmitting] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const problem = passwordProblem(password) || (password !== confirm ? "Those two passwords don't match." : '');
    if (problem) {
      setError(problem);
      return;
    }
    setError(null);
    setSubmitting(true);
    try {
      const res = await fetchWithTimeout('/api/auth/set-password', {
        method: 'POST',
        headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
        body: JSON.stringify({ token, newPassword: password }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string };
      if (!res.ok) throw new Error(body.error || 'Your password could not be saved. Try again.');
      setDone(true);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Your password could not be saved. Try again.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="auth-shell">
      <main className="auth-center">
        <section className="auth-card" aria-labelledby="set-password-heading">
          <div className="auth-card-header">
            <SamSyncLogo className="auth-logo" tone="chrome" />
          </div>
          <div className="auth-card-body">
            <div className="auth-intro">
              <h1 id="set-password-heading" className="auth-heading">
                Choose your password
              </h1>
              <p className="auth-subtitle">It works in Sync and ORBIT. Only you will know it.</p>
            </div>

            {error && (
              <div role="alert" className="alert-error">
                {error}
              </div>
            )}

            {done ? (
              <>
                <div role="status" className="alert-success">
                  Your password is saved. Sign in with it now. Anywhere you were already signed in has been signed out.
                </div>
                <a className="btn btn-primary auth-submit" href="/">
                  <LogIn size={15} aria-hidden="true" />
                  <span>Go to sign in</span>
                </a>
              </>
            ) : (
              token && (
                <form onSubmit={submit} className="auth-form">
                  <div className="form-group">
                    <label htmlFor="set-password">New password</label>
                    <input
                      id="set-password"
                      className="input"
                      type="password"
                      autoComplete="new-password"
                      aria-describedby="set-password-hint"
                      required
                      value={password}
                      onChange={(e) => setPassword(e.target.value)}
                      disabled={submitting}
                    />
                    <small id="set-password-hint" className="form-hint">
                      {PASSWORD_HINT}
                    </small>
                  </div>
                  <div className="form-group">
                    <label htmlFor="set-password-confirm">Type it again</label>
                    <input
                      id="set-password-confirm"
                      className="input"
                      type="password"
                      autoComplete="new-password"
                      required
                      value={confirm}
                      onChange={(e) => setConfirm(e.target.value)}
                      disabled={submitting}
                    />
                  </div>
                  <button type="submit" className="btn btn-primary auth-submit" disabled={submitting}>
                    <KeyRound size={15} aria-hidden="true" />
                    <span>{submitting ? 'Saving...' : 'Save my password'}</span>
                  </button>
                </form>
              )
            )}
          </div>
        </section>
      </main>
    </div>
  );
};
