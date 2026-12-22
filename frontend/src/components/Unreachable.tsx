import React, { useEffect } from 'react';

const POLL_MS = 10_000;

/** The API couldn't say who you are, which isn't the same as being signed out. */
export const Unreachable: React.FC = () => {
  useEffect(() => {
    const timer = window.setInterval(() => {
      // Only reload once sign-in can be checked again, or this would reload in a loop
      fetch('/api/auth/me', { credentials: 'include' })
        .then((res) => res.status < 500 && window.location.reload())
        .catch(() => undefined);
    }, POLL_MS);
    return () => window.clearInterval(timer);
  }, []);
  return (
    <div className="auth-loading-card-wrap">
      <div className="auth-loading-card" role="alert">
        <h1>Can't reach SAMSync</h1>
        <p>Check your connection. This page carries on by itself when the service is back.</p>
        <button type="button" className="btn" onClick={() => window.location.reload()}>
          Retry
        </button>
      </div>
    </div>
  );
};
