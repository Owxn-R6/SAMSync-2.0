import React, { useState } from 'react';
import { X } from 'lucide-react';

export interface ConfirmOptions {
  title: string;
  message?: string;
  confirmLabel: string;
  /** A word the admin has to type before the button works. */
  word?: string;
}

export const ConfirmDialog: React.FC<ConfirmOptions & { onClose: (ok: boolean) => void }> = ({ title, message, confirmLabel, word, onClose }) => {
  const [typed, setTyped] = useState('');
  const ready = !word || typed.trim().toUpperCase() === word;
  return (
    <div className="modal-backdrop confirm-backdrop">
      <div className="modal" role="dialog" aria-modal="true" aria-labelledby="confirm-title">
        <div className="modal-header">
          <h2 id="confirm-title">{title}</h2>
          <button type="button" className="btn btn-sm" onClick={() => onClose(false)} aria-label="Close"><X size={14} /></button>
        </div>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            if (ready) onClose(true);
          }}
        >
          <div className="modal-body">
            {message && <p className="confirm-message">{message}</p>}
            {word && (
              <div className="field">
                <label htmlFor="confirm-word">Type {word} to confirm</label>
                {/* data-nodiscard: typing here isn't an edit worth a "Discard changes?" */}
                <input id="confirm-word" type="text" autoComplete="off" data-nodiscard value={typed} onChange={(e) => setTyped(e.target.value)} />
              </div>
            )}
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" autoFocus={!word} onClick={() => onClose(false)}>Cancel</button>
            <button type="submit" className="btn btn-primary" disabled={!ready}>{confirmLabel}</button>
          </div>
        </form>
      </div>
    </div>
  );
};
