import { createRoot } from 'react-dom/client';
import { ConfirmDialog, ConfirmOptions } from '../components/ConfirmDialog';

/** The in-app replacement for window.confirm: resolves true only when the admin confirms. */
export function confirmDialog(options: ConfirmOptions): Promise<boolean> {
  const host = document.body.appendChild(document.createElement('div'));
  const root = createRoot(host);
  return new Promise((resolve) => {
    const close = (ok: boolean) => {
      root.unmount();
      host.remove();
      resolve(ok);
    };
    root.render(<ConfirmDialog {...options} onClose={close} />);
  });
}
