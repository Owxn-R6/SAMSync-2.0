import React, { useState } from 'react';
import { MailX } from 'lucide-react';
import { SamSyncLogo } from '../components/SamSyncLogo';
import { CSRF_HEADER, fetchWithTimeout } from '../api/client';

// Issue #138: the page a mailing list's unsubscribe link opens. No sign-in. The token is in the #fragment, so it never
// reaches a server log; it's taken out of the address bar at once.
function takeToken(): string {
  const token = new URLSearchParams(window.location.hash.slice(1)).get('t') ?? '';
  if (window.location.hash) window.history.replaceState(null, '', window.location.pathname);
  return token;
}

export const UnsubscribePage: React.FC = () => {
  const [token] = useState(takeToken);
  const [email, setEmail] = useState('');
  const [error, setError] = useState<string | null>(token ? null : 'This unsubscribe link is incomplete. Open it again from the email.');
  const [done, setDone] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      const res = await fetchWithTimeout('/api/unsubscribe', {
        method: 'POST',
        headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
        body: JSON.stringify({ token, email }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string; message?: string };
      if (!res.ok) throw new Error(body.error || 'That didn’t work. Try again in a minute.');
      setDone(body.message ?? 'Done.');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'That didn’t work. Try again in a minute.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="auth-shell">
      <main className="auth-center">
        <section className="auth-card" aria-labelledby="unsubscribe-heading">
          <div className="auth-card-header">
            <SamSyncLogo className="auth-logo" tone="chrome" />
          </div>
          <div className="auth-card-body">
            <div className="auth-intro">
              <h1 id="unsubscribe-heading" className="auth-heading">
                Unsubscribe
              </h1>
              <p className="auth-subtitle">Stop getting these emails. You don&apos;t need an account.</p>
            </div>

            {error && (
              <div role="alert" className="alert-error">
                {error}
              </div>
            )}

            {done ? (
              <div role="status" className="alert-success">
                {done}
              </div>
            ) : (
              token && (
                <form onSubmit={submit} className="auth-form">
                  <div className="form-group">
                    <label htmlFor="unsubscribe-email">The email address the message was sent to</label>
                    <input
                      id="unsubscribe-email"
                      className="input"
                      type="email"
                      autoComplete="email"
                      required
                      value={email}
                      onChange={(e) => setEmail(e.target.value)}
                      disabled={submitting}
                    />
                  </div>
                  <button type="submit" className="btn btn-primary auth-submit" disabled={submitting}>
                    <MailX size={15} aria-hidden="true" />
                    <span>{submitting ? 'Unsubscribing...' : 'Unsubscribe'}</span>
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
