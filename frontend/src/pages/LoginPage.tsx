import React, { useState } from 'react';
import { KeyRound, Lock, LogOut, ShieldCheck } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import samSyncLogo from '../assets/samsync-logo.png';

export const LoginPage: React.FC = () => {
  const { user, login, logout, changePassword } = useRole();
  const mustChangePassword = Boolean(user?.mustChangePassword);

  const [email, setEmail] = useState(user?.email ?? '');
  const [password, setPassword] = useState('');
  const [rememberMe, setRememberMe] = useState(false);
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSignIn = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      const signedIn = await login(email.trim(), password, rememberMe);
      if (signedIn.mustChangePassword) {
        setCurrentPassword(password);
        setPassword('');
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to sign in.');
    } finally {
      setSubmitting(false);
    }
  };

  const handlePasswordChange = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (newPassword.length < 12) {
      setError('New password must be at least 12 characters long.');
      return;
    }

    if (newPassword !== confirmPassword) {
      setError('New password and confirmation do not match.');
      return;
    }

    setSubmitting(true);
    try {
      await changePassword(currentPassword, newPassword);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to update password.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div
      style={{
        minHeight: '100vh',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        padding: 24,
        background: 'var(--band-gradient)',
      }}
    >
      <div
        className="card"
        style={{
          width: '100%',
          maxWidth: 440,
          padding: 32,
          borderRadius: 16,
          boxShadow: 'var(--shadow-lg)',
          background: 'var(--surface-solid)',
          border: '1px solid var(--border)',
        }}
      >
        <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', marginBottom: 24 }}>
          <img src={samSyncLogo} alt="SAMSync" style={{ height: 34, width: 'auto', marginBottom: 14 }} />
          <div
            style={{
              display: 'inline-flex',
              alignItems: 'center',
              gap: 6,
              padding: '4px 10px',
              borderRadius: 999,
              background: 'var(--accent-soft)',
              color: 'var(--accent)',
              fontSize: 12,
              fontWeight: 600,
              marginBottom: 8,
            }}
          >
            <ShieldCheck size={14} aria-hidden="true" />
            <span>Softcat SAM Operations &bull; Protected Access</span>
          </div>
          <h1 style={{ margin: 0, fontSize: 22, color: 'var(--text)' }}>
            {mustChangePassword ? 'Update Temporary Password' : 'Sign in to SAMSync'}
          </h1>
          <p style={{ margin: '6px 0 0', fontSize: 13.5, color: 'var(--muted)', textAlign: 'center' }}>
            {mustChangePassword
              ? `Signed in as ${user?.email}. Please set a new personal password (12+ characters) to continue.`
              : 'Enter your Softcat SAMSync credentials to access customer workspaces.'}
          </p>
        </div>

        {error && (
          <div
            role="alert"
            style={{
              marginBottom: 16,
              padding: '10px 12px',
              borderRadius: 8,
              background: 'var(--red-bg)',
              color: 'var(--red-fg)',
              fontSize: 13,
              fontWeight: 500,
            }}
          >
            {error}
          </div>
        )}

        {!mustChangePassword ? (
          <form onSubmit={handleSignIn} style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
            <div className="form-field">
              <label htmlFor="login-email">Work Email</label>
              <input
                id="login-email"
                type="email"
                autoComplete="username"
                required
                placeholder="name@softcat.com"
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                disabled={submitting}
              />
            </div>

            <div className="form-field">
              <label htmlFor="login-password">Password</label>
              <input
                id="login-password"
                type="password"
                autoComplete="current-password"
                required
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                disabled={submitting}
              />
            </div>

            <label
              htmlFor="login-remember-me"
              style={{
                display: 'flex',
                alignItems: 'center',
                gap: 8,
                fontSize: 13.5,
                color: 'var(--text)',
                cursor: 'pointer',
                userSelect: 'none',
              }}
            >
              <input
                id="login-remember-me"
                type="checkbox"
                checked={rememberMe}
                onChange={(e) => setRememberMe(e.target.checked)}
                disabled={submitting}
                style={{ width: 15, height: 15, accentColor: 'var(--accent)', cursor: 'pointer' }}
              />
              <span>Remember me on this device (30 days)</span>
            </label>

            <button
              type="submit"
              className="btn btn-primary"
              disabled={submitting}
              style={{ justifyContent: 'center', marginTop: 6, padding: '10px 16px' }}
            >
              <Lock size={15} aria-hidden="true" />
              <span>{submitting ? 'Signing in...' : 'Sign In'}</span>
            </button>
          </form>
        ) : (
          <form onSubmit={handlePasswordChange} style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
            <div className="form-field">
              <label htmlFor="current-password">Current / Temporary Password</label>
              <input
                id="current-password"
                type="password"
                autoComplete="current-password"
                required
                value={currentPassword}
                onChange={(e) => setCurrentPassword(e.target.value)}
                disabled={submitting}
              />
            </div>

            <div className="form-field">
              <label htmlFor="new-password">New Password (minimum 12 characters)</label>
              <input
                id="new-password"
                type="password"
                autoComplete="new-password"
                minLength={12}
                required
                value={newPassword}
                onChange={(e) => setNewPassword(e.target.value)}
                disabled={submitting}
              />
            </div>

            <div className="form-field">
              <label htmlFor="confirm-password">Confirm New Password</label>
              <input
                id="confirm-password"
                type="password"
                autoComplete="new-password"
                minLength={12}
                required
                value={confirmPassword}
                onChange={(e) => setConfirmPassword(e.target.value)}
                disabled={submitting}
              />
            </div>

            <button
              type="submit"
              className="btn btn-primary"
              disabled={submitting}
              style={{ justifyContent: 'center', marginTop: 6, padding: '10px 16px' }}
            >
              <KeyRound size={15} aria-hidden="true" />
              <span>{submitting ? 'Updating Password...' : 'Save New Password'}</span>
            </button>

            <button
              type="button"
              className="btn"
              disabled={submitting}
              onClick={() => void logout()}
              style={{ justifyContent: 'center' }}
            >
              <LogOut size={14} aria-hidden="true" />
              <span>Sign Out</span>
            </button>
          </form>
        )}
      </div>
    </div>
  );
};
