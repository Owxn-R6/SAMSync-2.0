import React, { useEffect, useState } from 'react';
import { X } from 'lucide-react';
import { MAX_RETIRE_REASON_LENGTH } from '../data/accountStatus';
import { MAX_HOT_TEXT_LENGTH } from '../data/hotCustomers';

function useEscape(onClose: () => void) {
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose]);
}

interface RetireProps {
  accountName: string;
  onConfirm: (reason: string) => Promise<void>;
  onClose: () => void;
}

/** Asks before retiring an account, with an optional reason for reporting. */
export const RetireAccountDialog: React.FC<RetireProps> = ({ accountName, onConfirm, onClose }) => {
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  useEscape(onClose);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError('');
    try {
      await onConfirm(reason.trim());
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to retire the customer.');
      setBusy(false);
    }
  };

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="retire-account-title"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 id="retire-account-title">Retire {accountName}?</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={submit}>
          <div className="modal-body">
            {error && (
              <div className="alert-error" role="alert">
                {error}
              </div>
            )}
            <p className="page-desc" style={{ marginTop: 0 }}>
              Use this when the customer has left the service. The customer and everything on it are kept for
              reporting, it is marked Retired and hidden from the Customers list unless you filter for it, and it
              shows as inactive in ORBIT. You can reinstate it later.
            </p>
            <div className="form-group full">
              <label htmlFor="retire-reason">Reason (optional)</label>
              <textarea
                id="retire-reason"
                className="input"
                rows={3}
                maxLength={MAX_RETIRE_REASON_LENGTH}
                value={reason}
                onChange={(e) => setReason(e.target.value)}
                placeholder="e.g. Contract ended, moved to another supplier"
              />
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary" disabled={busy}>
              {busy ? 'Retiring...' : 'Retire customer'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

interface DeleteProps {
  accountName: string;
  onConfirm: () => Promise<void>;
  onClose: () => void;
}

/** Asks an Admin to type the account's name before deleting it. */
export const DeleteAccountDialog: React.FC<DeleteProps> = ({ accountName, onConfirm, onClose }) => (
  <TypeNameToDeleteDialog name={accountName} confirmLabel="Delete customer" onConfirm={onConfirm} onClose={onClose}>
    The customer, its contacts, products and renewals disappear from Sync and ORBIT, and it drops out of
    reports. If the customer has just left, retire the customer instead so its data stays for reporting.
  </TypeNameToDeleteDialog>
);

interface TypeNameProps {
  name: string;
  confirmLabel: string;
  /** What deleting does. */
  children: React.ReactNode;
  onConfirm: () => Promise<void>;
  onClose: () => void;
}

export const TypeNameToDeleteDialog: React.FC<TypeNameProps> = ({ name, confirmLabel, children, onConfirm, onClose }) => {
  const [typed, setTyped] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  useEscape(onClose);
  const matches = typed.trim() === name.trim();

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!matches) return;
    setBusy(true);
    setError('');
    try {
      await onConfirm();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to delete.');
      setBusy(false);
    }
  };

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="delete-account-title"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 id="delete-account-title">Delete {name}?</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={submit}>
          <div className="modal-body">
            {error && (
              <div className="alert-error" role="alert">
                {error}
              </div>
            )}
            <p className="page-desc" style={{ marginTop: 0 }}>
              {children}
            </p>
            <div className="form-group full">
              <label htmlFor="delete-confirm">
                Type <strong>{name}</strong> to confirm
              </label>
              <input
                id="delete-confirm"
                className="input"
                autoComplete="off"
                value={typed}
                onChange={(e) => setTyped(e.target.value)}
              />
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-danger" disabled={!matches || busy}>
              {busy ? 'Deleting...' : confirmLabel}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

interface HotChangeProps {
  accountName: string;
  /** 'on' asks why the customer is being made HOT (required); 'off' asks how it was resolved (optional). */
  mode: 'on' | 'off';
  onConfirm: (text: string) => void | Promise<void>;
  onClose: () => void;
}

/** Asks for the reason when making a customer HOT, or the resolution when taking them off HOT. */
export const HotChangeDialog: React.FC<HotChangeProps> = ({ accountName, mode, onConfirm, onClose }) => {
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  useEscape(onClose);
  const on = mode === 'on';

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (on && !text.trim()) return;
    setBusy(true);
    setError('');
    try {
      await onConfirm(text.trim());
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to save.');
      setBusy(false);
    }
  };

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div className="modal" role="dialog" aria-modal="true" aria-labelledby="hot-change-title" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h3 id="hot-change-title">{on ? `Make ${accountName} HOT` : `Take ${accountName} off HOT`}</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={submit}>
          <div className="modal-body">
            {error && (
              <div className="alert-error" role="alert">
                {error}
              </div>
            )}
            <div className="form-group full">
              <label htmlFor="hot-change-text">{on ? 'Why is this customer HOT?' : 'How was it resolved? (optional)'}</label>
              <textarea
                id="hot-change-text"
                className="input"
                rows={3}
                autoFocus
                required={on}
                maxLength={MAX_HOT_TEXT_LENGTH}
                value={text}
                onChange={(e) => setText(e.target.value)}
                placeholder={on ? 'e.g. Vendor audit letter received, renewal at risk' : 'e.g. Audit closed with no findings'}
              />
            </div>
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary" disabled={busy || (on && !text.trim())}>
              {on ? 'Make HOT' : 'Remove HOT'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
