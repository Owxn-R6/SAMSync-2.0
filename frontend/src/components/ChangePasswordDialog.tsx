import React, { useEffect, useState } from 'react';
import { Eye, EyeOff, KeyRound, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { PASSWORD_HINT, passwordProblem } from '../auth/passwordRules';

// "Change your password", opened by clicking your name at the bottom of the menu.
// One password for SAMSync and ORBIT, so changing it here changes it there too.
// ORBIT has the same box on its name button (orbit/web/northstar/pages/people.js, myPassBox)
export const ChangePasswordDialog: React.FC<{ onClose: () => void }> = ({ onClose }) => {
  const { changePassword, isAuthenticatedMode } = useRole();
  const { showToast } = useToast();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [again, setAgain] = useState('');
  const [show, setShow] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !saving) onClose();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose, saving]);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (saving) return;
    if (!current) return setError('Type your current password.');
    const problem = passwordProblem(next);
    if (problem) return setError(problem);
    if (next !== again) return setError("Those two new passwords don't match.");
    if (next === current) return setError('Choose a different password from your current one.');
    setError(null);

    // Demo mode has no accounts, so nothing is saved: the checks above are what it shows
    if (!isAuthenticatedMode) {
      showToast('Demo mode: that password passes the rules, but nothing was saved.');
      onClose();
      return;
    }

    setSaving(true);
    try {
      await changePassword(current, next);
      showToast('Password changed. Use the new one for SAMSync and ORBIT.');
      onClose();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to change your password.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="overlay-center" data-dismiss onClick={() => !saving && onClose()}>
      <div
        className="modal pw-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="change-pw-title"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 id="change-pw-title">Change your password</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose} disabled={saving}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={submit} noValidate>
          <div className="modal-body">
            <p className="pw-modal-note">One password opens both SAMSync and ORBIT, so this changes it for both.</p>
            {error && (
              <div className="alert-error" role="alert">
                {error}
              </div>
            )}
            <div className="form-group">
              <label htmlFor="cp-current">Current password</label>
              <input
                id="cp-current"
                className="input"
                type="password"
                autoComplete="current-password"
                value={current}
                onChange={(e) => setCurrent(e.target.value)}
                disabled={saving}
                autoFocus
              />
            </div>
            <div className="form-group">
              <label htmlFor="cp-new">New password</label>
              <div className="auth-password-wrap">
                <input
                  id="cp-new"
                  className="input"
                  type={show ? 'text' : 'password'}
                  autoComplete="new-password"
                  aria-describedby="cp-hint"
                  value={next}
                  onChange={(e) => setNext(e.target.value)}
                  disabled={saving}
                />
                <button
                  type="button"
                  className="auth-eye-btn"
                  onClick={() => setShow((v) => !v)}
                  aria-label={show ? 'Hide password' : 'Show password'}
                >
                  {show ? <EyeOff size={16} aria-hidden="true" /> : <Eye size={16} aria-hidden="true" />}
                </button>
              </div>
              <small id="cp-hint" className="form-hint">
                {PASSWORD_HINT}
              </small>
            </div>
            <div className="form-group">
              <label htmlFor="cp-again">Type it again</label>
              <input
                id="cp-again"
                className="input"
                type={show ? 'text' : 'password'}
                autoComplete="new-password"
                value={again}
                onChange={(e) => setAgain(e.target.value)}
                disabled={saving}
              />
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose} disabled={saving}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary" disabled={saving}>
              <KeyRound size={15} aria-hidden="true" />
              <span>{saving ? 'Saving…' : 'Change password'}</span>
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
