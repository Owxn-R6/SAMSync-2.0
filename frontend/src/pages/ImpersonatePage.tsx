import React, { useEffect, useRef, useState } from 'react';
import { SamSyncLogo } from '../components/SamSyncLogo';
import { CSRF_HEADER, fetchWithTimeout } from '../api/client';

// The admin console's "impersonate" link opens this page. The one-time token is in the #fragment, so it never reaches a
// server log or a proxy; it's taken out of the address bar at once and posted to the API.
function takeToken(): string {
  const token = new URLSearchParams(window.location.hash.slice(1)).get('token') ?? '';
  if (window.location.hash) window.history.replaceState(null, '', window.location.pathname);
  return token;
}

export const ImpersonatePage: React.FC = () => {
  const [token] = useState(takeToken);
  const [error, setError] = useState<string | null>(
    token ? null : 'This impersonation link is incomplete. Start again from the admin console.',
  );
  const started = useRef(false);

  useEffect(() => {
    // The token works once, so it's only ever sent once (React runs effects twice in development).
    if (!token || started.current) return;
    started.current = true;
    void (async () => {
      try {
        const res = await fetchWithTimeout('/api/auth/impersonate/consume', {
          method: 'POST',
          headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
          body: JSON.stringify({ token }),
        });
        if (res.ok) {
          window.location.replace('/');
          return;
        }
        const body = (await res.json().catch(() => ({}))) as { error?: string };
        setError(body.error || 'This impersonation link has expired or was already used. Start again from the admin console.');
      } catch {
        setError('That didn’t work. Check your connection and start again from the admin console.');
      }
    })();
  }, [token]);

  return (
    <div className="auth-shell">
      <main className="auth-center">
        <section className="auth-card" aria-labelledby="impersonate-heading">
          <div className="auth-card-header">
            <SamSyncLogo className="auth-logo" tone="chrome" />
          </div>
          <div className="auth-card-body">
            <div className="auth-intro">
              <h1 id="impersonate-heading" className="auth-heading">
                Impersonate a user
              </h1>
            </div>
            {error ? (
              <>
                <div role="alert" className="alert-error">
                  {error}
                </div>
                <a href="/">Go to Sync</a>
              </>
            ) : (
              <p role="status">Signing you in…</p>
            )}
          </div>
        </section>
      </main>
    </div>
  );
};
