import { useEffect, useState, type ReactNode } from 'react';
import { useRole } from '../../auth/RoleContext';

/** A link to a page of the admin console, for Admins only. Nothing when the console's address isn't set. */
export function AdminConsoleLink({ path, children }: { path: string; children: ReactNode }) {
  const isAdmin = useRole().role === 'Admin';
  const [base, setBase] = useState<string | null>(null);
  // The same address the platform switcher uses (Layout reads it from /api/health)
  useEffect(() => {
    if (!isAdmin) return;
    let cancelled = false;
    fetch('/api/health')
      .then((r) => (r.ok ? (r.json() as Promise<{ adminConsoleUrl?: string | null }>) : null))
      .then((d) => {
        if (!cancelled) setBase(d?.adminConsoleUrl || null);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [isAdmin]);
  if (!isAdmin || !base) return null;
  return (
    <a className="table-link" href={`${base.replace(/\/+$/, '')}${path}`} target="_blank" rel="noopener noreferrer">
      {children}
    </a>
  );
}
