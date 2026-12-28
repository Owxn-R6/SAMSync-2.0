import { flushSync } from 'react-dom';
import { createRoot } from 'react-dom/client';

export interface ConfirmOptions {
  title: string;
  /** What happens, and whether it can be undone. */
  message: string;
  confirmLabel: string;
  danger?: boolean;
}

/**
 * The in-app replacement for window.confirm. It is a .modal, so utils/dialogFocus.ts moves focus to Cancel,
 * keeps Tab inside, closes it on Escape and returns focus to whatever opened it.
 */
export function confirmDialog({ title, message, confirmLabel, danger }: ConfirmOptions): Promise<boolean> {
  return new Promise((resolve) => {
    const host = document.body.appendChild(document.createElement('div'));
    const root = createRoot(host);
    const close = (ok: boolean) => {
      window.removeEventListener('popstate', cancel);
      root.unmount();
      host.remove();
      resolve(ok);
    };
    // Back/forward leaves the page that asked, so the answer is no
    const cancel = () => close(false);
    window.addEventListener('popstate', cancel);
    flushSync(() =>
      root.render(
        <div className="overlay-center">
          <div className="modal" role="alertdialog" aria-modal="true" aria-labelledby="confirm-dialog-title" aria-describedby="confirm-dialog-message">
            <div className="modal-header">
              <h3 id="confirm-dialog-title">{title}</h3>
            </div>
            <div className="modal-body">
              <p id="confirm-dialog-message">{message}</p>
            </div>
            <div className="modal-footer">
              <button type="button" className="btn" onClick={cancel}>
                Cancel
              </button>
              <button type="button" className={`btn ${danger ? 'btn-danger' : 'btn-primary'}`} onClick={() => close(true)}>
                {confirmLabel}
              </button>
            </div>
          </div>
        </div>
      )
    );
  });
}
