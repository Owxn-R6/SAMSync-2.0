import React, { useState } from 'react';
import { KeyRound, LogOut } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';

interface ChangeTemporaryPasswordPageProps {
  email: string;
  onChanged: () => Promise<void>;
  onLogout: () => Promise<void>;
}

// Issue #12: an admin signed in with a temporary password must choose their own before anything else.
// The API refuses every other call until they do, so this page is the only way in.
// The rules themselves are checked by the API (PasswordRules, the same as SAMSync and ORBIT).
export const ChangeTemporaryPasswordPage: React.FC<ChangeTemporaryPasswordPageProps> = ({ email, onChanged, onLogout }) => {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [again, setAgain] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving) return;
    if (next !== again) {
      setError("Those two new passwords don't match.");
      return;
    }
    if (next === current) {
      setError('Choose a different password from the temporary one.');
      return;
    }
    setError(null);
    setSaving(true);
    try {
      await adminApi.post('/api/auth/change-password', { currentPassword: current, newPassword: next });
      await onChanged();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Unable to reach Admin Console API.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="login-shell">
      <div className="login-card">
        <div className="login-card-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10, marginBottom: 6 }}>
            <KeyRound size={22} />
            <strong style={{ fontSize: 16 }}>Choose your own password</strong>
          </div>
          <div style={{ fontSize: 12.5, opacity: 0.85 }}>
            {email} is signed in with a temporary password. Choose a new one to carry on. It works for SAMSync and ORBIT too.
          </div>
        </div>
        <form className="login-card-body" onSubmit={(e) => void handleSubmit(e)}>
          {error && <div className="banner banner-error" style={{ marginBottom: 0 }} role="alert">{error}</div>}
          <div className="field">
            <label htmlFor="temp-current">Temporary password</label>
            <input
              id="temp-current"
              type="password"
              required
              autoComplete="current-password"
              value={current}
              onChange={(e) => setCurrent(e.target.value)}
            />
          </div>
          <div className="field">
            <label htmlFor="temp-new">New password</label>
            <input
              id="temp-new"
              type="password"
              required
              autoComplete="new-password"
              value={next}
              onChange={(e) => setNext(e.target.value)}
            />
          </div>
          <div className="field">
            <label htmlFor="temp-again">New password again</label>
            <input
              id="temp-again"
              type="password"
              required
              autoComplete="new-password"
              value={again}
              onChange={(e) => setAgain(e.target.value)}
            />
          </div>
          <button type="submit" className="btn btn-primary" disabled={saving} style={{ justifyContent: 'center' }}>
            <KeyRound size={15} />
            <span>{saving ? 'Saving...' : 'Save password and continue'}</span>
          </button>
          <button type="button" className="btn" onClick={() => void onLogout()} style={{ justifyContent: 'center' }}>
            <LogOut size={15} />
            <span>Sign out</span>
          </button>
        </form>
      </div>
    </div>
  );
};
