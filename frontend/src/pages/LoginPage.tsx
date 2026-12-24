import React, { useState } from 'react';
import {
  ArrowLeft,
  Eye,
  EyeOff,
  KeyRound,
  Lock,
  LogOut,
  Mail,
  Moon,
  Send,
  Sun,
  UserPlus,
} from 'lucide-react';
import { SamSyncLogo } from '../components/SamSyncLogo';
import { useRole } from '../auth/RoleContext';
import { PASSWORD_HINT, passwordProblem } from '../auth/passwordRules';
import { useTheme } from '../context/ThemeContext';
import { prefetchAuthenticatedWorkspace } from '../routePrefetch';
import { RoleName } from '../types';
import { CSRF_HEADER, fetchWithTimeout } from '../api/client';
import { Combobox } from '../components/Combobox';

type AuthView = 'signin' | 'forgot' | 'request';

const REQUESTABLE_ROLES: { value: RoleName; label: string }[] = [
  { value: 'Consultant', label: 'Consultant (Healthchecks & Consultancy)' },
  { value: 'Support', label: 'Support (Cases, Telemetry & Mappings)' },
  { value: 'Lead', label: 'Lead (SAM Intelligence & Operations)' },
  { value: 'CJT', label: 'CJT (Commercial & Billing)' },
  { value: 'ReadOnly', label: 'ReadOnly (Reporting & Read Access)' },
];

export const LoginPage: React.FC = () => {
  const { user, login, logout, changePassword, sessionExpired } = useRole();
  const { theme, toggleTheme } = useTheme();
  const mustChangePassword = Boolean(user?.mustChangePassword);

  const [view, setView] = useState<AuthView>('signin');

  // Sign In state
  const [email, setEmail] = useState(user?.email ?? '');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [rememberMe, setRememberMe] = useState(false);

  // Forced password change state
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [showNewPassword, setShowNewPassword] = useState(false);

  // Forgot password state
  const [forgotEmail, setForgotEmail] = useState('');
  const [forgotResult, setForgotResult] = useState<string | null>(null);

  // Request access state
  const [reqName, setReqName] = useState('');
  const [reqEmail, setReqEmail] = useState('');
  const [reqTeam, setReqTeam] = useState('');
  const [reqRole, setReqRole] = useState<RoleName>('Consultant');
  const [reqJustification, setReqJustification] = useState('');
  const [requestResult, setRequestResult] = useState<string | null>(null);

  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const switchView = (next: AuthView) => {
    setError(null);
    if (next === 'forgot' && !forgotEmail && email) {
      setForgotEmail(email);
    }
    if (next !== 'forgot') {
      setForgotResult(null);
    }
    if (next !== 'request') {
      setRequestResult(null);
    }
    setView(next);
  };

  const handleSignIn = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    prefetchAuthenticatedWorkspace();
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

    const problem = passwordProblem(newPassword);
    if (problem) {
      setError(problem);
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

  const handleForgotSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setForgotResult(null);
    setSubmitting(true);
    try {
      const res = await fetchWithTimeout('/api/auth/forgot-password', {
        method: 'POST',
        headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
        body: JSON.stringify({ email: forgotEmail.trim() }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string; message?: string };
      if (!res.ok) {
        throw new Error(body.error || 'Unable to submit password reset request.');
      }
      setForgotResult(
        body.message ||
          'Automated reset emails are not connected yet. Sync Admins have been alerted to issue a temporary password.'
      );
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to submit password reset request.');
    } finally {
      setSubmitting(false);
    }
  };

  const handleAccessRequestSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);
    setRequestResult(null);
    setSubmitting(true);
    try {
      const res = await fetchWithTimeout('/api/auth/request-access', {
        method: 'POST',
        headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
        body: JSON.stringify({
          fullName: reqName.trim(),
          email: reqEmail.trim(),
          teamName: reqTeam.trim() || null,
          requestedRole: reqRole,
          justification: reqJustification.trim() || null,
        }),
      });
      const body = (await res.json().catch(() => ({}))) as { error?: string; message?: string };
      if (!res.ok) {
        throw new Error(body.error || 'Unable to submit access request.');
      }
      setRequestResult(
        body.message ||
          'Your access request has been submitted. Sync Admins have been alerted to approve or decline it.'
      );
      setReqName('');
      setReqEmail('');
      setReqTeam('');
      setReqRole('Consultant');
      setReqJustification('');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to submit access request.');
    } finally {
      setSubmitting(false);
    }
  };

  const headingText = mustChangePassword
    ? 'Update your password'
    : view === 'forgot'
      ? 'Reset your password'
      : view === 'request'
        ? 'Request Sync access'
        : 'Sign in to Sync';

  const subtitleText = mustChangePassword
    ? `Signed in as ${user?.email}. Choose a new personal password before entering the workspace. It works in Sync and ORBIT.`
    : view === 'forgot'
      ? 'Enter your Softcat email address to alert an administrator for a temporary password reset.'
      : view === 'request'
        ? 'Submit your details for an Admin to review and provision your Sync account.'
        : 'Use your Softcat Sync credentials to access customer workspaces.';

  return (
    <div className="auth-shell">
      <div className="auth-theme-bar">
        <button
          type="button"
          className="btn btn-ghost"
          onClick={toggleTheme}
          aria-label={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
          title={`Switch to ${theme === 'light' ? 'Dark' : 'Light'} Mode`}
        >
          {theme === 'light' ? (
            <Moon size={16} strokeWidth={1.5} aria-hidden="true" />
          ) : (
            <Sun size={16} strokeWidth={1.5} aria-hidden="true" />
          )}
          <span>{theme === 'light' ? 'Dark mode' : 'Light mode'}</span>
        </button>
      </div>

      <main className="auth-center">
        <section className="auth-card" aria-labelledby="auth-heading">
          <div className="auth-card-header">
            <SamSyncLogo className="auth-logo" tone="chrome" />
            <span className="auth-header-scope">Softcat Internal</span>
          </div>

          <div className="auth-card-body">
            <div className="auth-intro">
              <h1 id="auth-heading" className="auth-heading">
                {headingText}
              </h1>
              <p className="auth-subtitle">{subtitleText}</p>
            </div>

            {sessionExpired && !error && (
              <div role="status" className="alert-error">
                Your session has ended. Sign in to go back to the page you were on.
              </div>
            )}

            {error && (
              <div role="alert" className="alert-error">
                {error}
              </div>
            )}

            {mustChangePassword ? (
              <form onSubmit={handlePasswordChange} className="auth-form">
                <div className="form-group">
                  <label htmlFor="current-password">Current or Temporary Password</label>
                  <input
                    id="current-password"
                    className="input"
                    type="password"
                    autoComplete="current-password"
                    required
                    value={currentPassword}
                    onChange={(e) => setCurrentPassword(e.target.value)}
                    disabled={submitting}
                  />
                </div>

                <div className="form-group">
                  <label htmlFor="new-password">New Password</label>
                  <div className="auth-password-wrap">
                    <input
                      id="new-password"
                      className="input"
                      type={showNewPassword ? 'text' : 'password'}
                      autoComplete="new-password"
                      aria-describedby="new-password-hint"
                      minLength={12}
                      required
                      value={newPassword}
                      onChange={(e) => setNewPassword(e.target.value)}
                      disabled={submitting}
                    />
                    <button
                      type="button"
                      className="auth-eye-btn"
                      onClick={() => setShowNewPassword((v) => !v)}
                      aria-label={showNewPassword ? 'Hide password' : 'Show password'}
                    >
                      {showNewPassword ? <EyeOff size={16} aria-hidden="true" /> : <Eye size={16} aria-hidden="true" />}
                    </button>
                  </div>
                  <small id="new-password-hint" className="form-hint">
                    {PASSWORD_HINT}
                  </small>
                </div>

                <div className="form-group">
                  <label htmlFor="confirm-password">Confirm New Password</label>
                  <input
                    id="confirm-password"
                    className="input"
                    type={showNewPassword ? 'text' : 'password'}
                    autoComplete="new-password"
                    minLength={12}
                    required
                    value={confirmPassword}
                    onChange={(e) => setConfirmPassword(e.target.value)}
                    disabled={submitting}
                  />
                </div>

                <div className="auth-actions-stack">
                  <button type="submit" className="btn btn-primary auth-submit" disabled={submitting}>
                    <KeyRound size={15} aria-hidden="true" />
                    <span>{submitting ? 'Updating Password...' : 'Save New Password'}</span>
                  </button>

                  <button
                    type="button"
                    className="btn auth-submit"
                    disabled={submitting}
                    onClick={() => void logout()}
                  >
                    <LogOut size={14} aria-hidden="true" />
                    <span>Sign Out</span>
                  </button>
                </div>
              </form>
            ) : view === 'signin' ? (
              <>
                <form onSubmit={handleSignIn} className="auth-form">
                  <div className="form-group">
                    <label htmlFor="login-email">Work Email</label>
                    <input
                      id="login-email"
                      className="input"
                      type="email"
                      autoComplete="username"
                      required
                      placeholder="name@softcat.com"
                      value={email}
                      onFocus={prefetchAuthenticatedWorkspace}
                      onChange={(e) => setEmail(e.target.value)}
                      disabled={submitting}
                    />
                  </div>

                  <div className="form-group">
                    <label htmlFor="login-password">Password</label>
                    <div className="auth-password-wrap">
                      <input
                        id="login-password"
                        className="input"
                        type={showPassword ? 'text' : 'password'}
                        autoComplete="current-password"
                        required
                        placeholder="Enter your password"
                        value={password}
                        onFocus={prefetchAuthenticatedWorkspace}
                        onChange={(e) => setPassword(e.target.value)}
                        disabled={submitting}
                      />
                      <button
                        type="button"
                        className="auth-eye-btn"
                        onClick={() => setShowPassword((v) => !v)}
                        aria-label={showPassword ? 'Hide password' : 'Show password'}
                      >
                        {showPassword ? <EyeOff size={16} aria-hidden="true" /> : <Eye size={16} aria-hidden="true" />}
                      </button>
                    </div>
                  </div>

                  <div className="auth-row-between">
                    <label htmlFor="login-remember-me" className="auth-check">
                      <input
                        id="login-remember-me"
                        type="checkbox"
                        checked={rememberMe}
                        onChange={(e) => setRememberMe(e.target.checked)}
                        disabled={submitting}
                      />
                      <span>Remember me (30 days)</span>
                    </label>

                    <button
                      type="button"
                      className="auth-link-btn"
                      onClick={() => switchView('forgot')}
                      disabled={submitting}
                    >
                      Forgot password?
                    </button>
                  </div>

                  <button type="submit" className="btn btn-primary auth-submit" disabled={submitting}>
                    <Lock size={15} aria-hidden="true" />
                    <span>{submitting ? 'Signing in...' : 'Sign In'}</span>
                  </button>
                </form>

                <div className="auth-footer">
                  <span>Need access to Sync?</span>
                  <button
                    type="button"
                    className="auth-link-btn"
                    onClick={() => switchView('request')}
                    disabled={submitting}
                  >
                    Request access
                  </button>
                </div>
              </>
            ) : view === 'forgot' ? (
              <>
                {forgotResult ? (
                  <div className="alert-info" role="status">
                    {forgotResult}
                  </div>
                ) : (
                  <div className="alert-info">
                    Automated email delivery is not connected yet. Submitting alerts Sync Admins in the console so
                    they can issue a temporary password for your account.
                  </div>
                )}

                <form onSubmit={handleForgotSubmit} className="auth-form">
                  <div className="form-group">
                    <label htmlFor="forgot-email">Work Email</label>
                    <input
                      id="forgot-email"
                      className="input"
                      type="email"
                      autoComplete="username"
                      required
                      placeholder="name@softcat.com"
                      value={forgotEmail}
                      onChange={(e) => setForgotEmail(e.target.value)}
                      disabled={submitting}
                    />
                  </div>

                  <button type="submit" className="btn btn-primary auth-submit" disabled={submitting}>
                    <Mail size={15} aria-hidden="true" />
                    <span>{submitting ? 'Sending alert...' : 'Notify Admins for Password Reset'}</span>
                  </button>
                </form>

                <div className="auth-footer">
                  <button
                    type="button"
                    className="btn"
                    onClick={() => switchView('signin')}
                    disabled={submitting}
                  >
                    <ArrowLeft size={14} aria-hidden="true" />
                    <span>Back to Sign In</span>
                  </button>

                  <button
                    type="button"
                    className="auth-link-btn"
                    onClick={() => switchView('request')}
                    disabled={submitting}
                  >
                    Request new access
                  </button>
                </div>
              </>
            ) : (
              <>
                {requestResult && (
                  <div className="alert-success" role="status">
                    {requestResult}
                  </div>
                )}

                <form onSubmit={handleAccessRequestSubmit} className="auth-form">
                  <div className="form-group">
                    <label htmlFor="req-name">Full Name</label>
                    <input
                      id="req-name"
                      className="input"
                      type="text"
                      required
                      placeholder="Alex Morgan"
                      value={reqName}
                      onChange={(e) => setReqName(e.target.value)}
                      disabled={submitting}
                    />
                  </div>

                  <div className="form-group">
                    <label htmlFor="req-email">Work Email</label>
                    <input
                      id="req-email"
                      className="input"
                      type="email"
                      required
                      placeholder="name@softcat.com"
                      value={reqEmail}
                      onChange={(e) => setReqEmail(e.target.value)}
                      disabled={submitting}
                    />
                  </div>

                  <div className="form-grid">
                    <div className="form-group">
                      <label htmlFor="req-team">Team (optional)</label>
                      <input
                        id="req-team"
                        className="input"
                        type="text"
                        placeholder="SAM Technical"
                        value={reqTeam}
                        onChange={(e) => setReqTeam(e.target.value)}
                        disabled={submitting}
                      />
                    </div>

                    <div className="form-group">
                      <label htmlFor="req-role">Requested Role</label>
                      <Combobox
                        id="req-role"
                        className="select"
                        value={reqRole}
                        onChange={(e) => setReqRole(e.target.value as RoleName)}
                        disabled={submitting}
                      >
                        {REQUESTABLE_ROLES.map((opt) => (
                          <option key={opt.value} value={opt.value}>
                            {opt.label}
                          </option>
                        ))}
                      </Combobox>
                    </div>
                  </div>

                  <div className="form-group">
                    <label htmlFor="req-justification">Access Note (optional)</label>
                    <textarea
                      id="req-justification"
                      className="textarea"
                      rows={2}
                      placeholder="Briefly share which accounts or tasks you support"
                      value={reqJustification}
                      onChange={(e) => setReqJustification(e.target.value)}
                      disabled={submitting}
                    />
                  </div>

                  <button type="submit" className="btn btn-primary auth-submit" disabled={submitting}>
                    <UserPlus size={15} aria-hidden="true" />
                    <span>{submitting ? 'Submitting request...' : 'Submit Access Request'}</span>
                    {!submitting && <Send size={13} aria-hidden="true" />}
                  </button>
                </form>

                <div className="auth-footer">
                  <button
                    type="button"
                    className="btn"
                    onClick={() => switchView('signin')}
                    disabled={submitting}
                  >
                    <ArrowLeft size={14} aria-hidden="true" />
                    <span>Back to Sign In</span>
                  </button>
                </div>
              </>
            )}
          </div>
        </section>
      </main>

      <footer className="auth-page-foot">
        Softcat SAM Operations &bull; Protected Internal Workspace
      </footer>
    </div>
  );
};
