import React, { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { CheckCircle2, Info, AlertCircle, X } from 'lucide-react';
import { ApiError } from '../api/client';

export type ToastType = 'success' | 'error' | 'info';

interface ToastItem {
  id: string;
  message: string;
  type: ToastType;
}

interface ToastContextValue {
  showToast: (message: string, type?: ToastType) => void;
}

const ToastContext = createContext<ToastContextValue | undefined>(undefined);

export const ToastProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [toasts, setToasts] = useState<ToastItem[]>([]);

  const dismiss = useCallback((id: string) => {
    setToasts((prev) => prev.filter((t) => t.id !== id));
  }, []);

  const showToast = useCallback(
    (message: string, type: ToastType = 'success') => {
      const id = `toast-${Date.now()}-${Math.random().toString(36).slice(2, 6)}`;
      // Errors stay until dismissed (WCAG 2.2.1), so they are the last to be pushed out; a repeat replaces itself
      setToasts((prev) => {
        const next = [...prev.filter((t) => t.message !== message), { id, message, type }];
        while (next.length > 4) next.splice(Math.max(0, next.findIndex((t) => t.type !== 'error')), 1);
        return next;
      });
      if (type !== 'error') window.setTimeout(() => dismiss(id), 3600);
    },
    [dismiss]
  );

  // Issue #29: an API call no page caught still gets a message, and the page stays as it was
  useEffect(() => {
    const onRejection = (e: PromiseRejectionEvent) => {
      if (!(e.reason instanceof ApiError)) return;
      e.preventDefault();
      if (e.reason.status !== 401) showToast(e.reason.message, 'error');
    };
    window.addEventListener('unhandledrejection', onRejection);
    return () => window.removeEventListener('unhandledrejection', onRejection);
  }, [showToast]);

  return (
    <ToastContext.Provider value={{ showToast }}>
      {children}
      <div className="toast-stack" role="status" aria-live="polite">
        {toasts.map((t) => (
          <div key={t.id} className={`toast toast-${t.type}`} role={t.type === 'error' ? 'alert' : undefined}>
            {t.type === 'success' && <CheckCircle2 size={16} aria-hidden="true" />}
            {t.type === 'error' && <AlertCircle size={16} aria-hidden="true" />}
            {t.type === 'info' && <Info size={16} aria-hidden="true" />}
            <span style={{ flex: 1 }}>{t.message}</span>
            <button
              type="button"
              className="btn-icon"
              aria-label="Dismiss notification"
              onClick={() => dismiss(t.id)}
            >
              <X size={14} />
            </button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
};

export function useToast(): ToastContextValue {
  const ctx = useContext(ToastContext);
  if (!ctx) throw new Error('useToast must be used within ToastProvider');
  return ctx;
}
