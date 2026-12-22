import React, { useState } from 'react';
import { Lock, ShieldCheck } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';

interface LoginPageProps {
  onLoggedIn: () => Promise<void>;
  sessionExpired?: boolean;
}

export const LoginPage: React.FC<LoginPageProps> = ({ onLoggedIn, sessionExpired }) => {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [rememberMe, setRememberMe] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      await adminApi.post('/api/auth/login', { email, password, rememberMe });
      await onLoggedIn();
    } catch (err) {
      if (err instanceof ApiError) {
        setError(err.message);
      } else {
        setError('Unable to reach Admin Console API.');
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="login-shell">
      <div className="login-card">
        <div className="login-card-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 6 }}>
            <ShieldCheck size={22} />
            <strong style={{ fontSize: 16 }}>SAMSync &amp; ORBIT Admin Console</strong>
          </div>
          <div style={{ fontSize: 12.5, opacity: 0.85 }}>
            Restricted control plane for platform administrators (`Admin` role required).
          </div>
        </div>
        <form className="login-card-body" onSubmit={(e) => void handleSubmit(e)}>
          {sessionExpired && !error && (
            <div className="banner banner-warn" role="status" style={{ marginBottom: 0 }}>
              Your session has ended. Sign in to go back to the page you were on.
            </div>
          )}
          {error && <div className="banner banner-error" style={{ marginBottom: 0 }}>{error}</div>}
          <div className="field">
            <label htmlFor="login-email">Work email</label>
            <input
              id="login-email"
              type="email"
              required
              autoComplete="email"
              placeholder="name@softcat.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          </div>
          <div className="field">
            <label htmlFor="login-password">Password</label>
            <input
              id="login-password"
              type="password"
              required
              autoComplete="current-password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
            <input
              type="checkbox"
              checked={rememberMe}
              onChange={(e) => setRememberMe(e.target.checked)}
            />
            Keep me signed in for 30 days
          </label>
          <button type="submit" className="btn btn-primary" disabled={submitting} style={{ justifyContent: 'center' }}>
            <Lock size={15} />
            <span>{submitting ? 'Signing in...' : 'Sign in to Admin Console'}</span>
          </button>
        </form>
      </div>
    </div>
  );
};
