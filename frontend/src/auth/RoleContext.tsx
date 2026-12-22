import React, { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { CSRF_HEADER, fetchWithTimeout, isLocalDevHost } from '../api/client';
import { AppUser, AuthUser, ImpersonationInfo, RoleName } from '../types';
import { clearCustomerData } from './clearCustomerData';

export type PermissionAction =
  | 'accounts:write'
  | 'accounts:lists'
  | 'accounts:retire'
  | 'accounts:delete'
  | 'consultancy:write'
  | 'consultancy:finance'
  | 'tasks:write'
  | 'documents:write'
  | 'cases:write'
  | 'cases:delete'
  | 'mappings:write'
  | 'users:manage'
  | 'dataquality:read'
  | 'escalations:read'
  | 'reporting:export'
  | 'pages:edit'
  | 'automation:manage'
  | 'calendar:write'
  | 'calendar:manage'
  | 'releases:write';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated' | 'local_demo' | 'unreachable';

const ROLE_PERMISSIONS: Record<RoleName, PermissionAction[]> = {
  Admin: [
    'accounts:write',
    'dataquality:read',
    'escalations:read',
    'accounts:lists',
    'accounts:retire',
    'accounts:delete',
    'consultancy:write',
    'consultancy:finance',
    'tasks:write',
    'documents:write',
    'cases:write',
    'cases:delete',
    'mappings:write',
    'users:manage',
    'reporting:export',
    'pages:edit',
    'automation:manage',
    'calendar:write',
    'calendar:manage',
    'releases:write',
  ],
  Lead: [
    'accounts:write',
    'dataquality:read',
    'escalations:read',
    'accounts:lists',
    'accounts:retire',
    'consultancy:write',
    'consultancy:finance',
    'tasks:write',
    'documents:write',
    'cases:write',
    'cases:delete',
    'mappings:write',
    'reporting:export',
    'pages:edit',
    'automation:manage',
    'calendar:write',
    'calendar:manage',
    'releases:write',
  ],
  Consultant: [
    'accounts:write',
    'consultancy:write',
    'tasks:write',
    'documents:write',
    'reporting:export',
    'calendar:write',
    'releases:write',
  ],
  Support: [
    'accounts:write',
    'cases:write',
    'mappings:write',
    'reporting:export',
    'calendar:write',
    'releases:write',
  ],
  CJT: ['accounts:retire', 'consultancy:write', 'consultancy:finance', 'reporting:export', 'calendar:write'],
  ReadOnly: ['reporting:export'],
};

const ROLE_USER_NAMES: Record<RoleName, string> = {
  Admin: 'Alex Morgan',
  Lead: 'Samira Patel',
  Consultant: 'Jordan Reed',
  Support: 'Casey Brooks',
  CJT: 'Taylor Green',
  ReadOnly: 'Riley Quinn',
};

function normalizeRole(value: string | undefined): RoleName {
  if (
    value === 'Admin' ||
    value === 'Lead' ||
    value === 'Consultant' ||
    value === 'Support' ||
    value === 'CJT' ||
    value === 'ReadOnly'
  ) {
    return value;
  }
  return 'ReadOnly';
}

interface RoleContextValue {
  role: RoleName;
  setRole: (role: RoleName) => void;
  currentUserName: string;
  can: (action: PermissionAction) => boolean;
  roleMatrix: Record<RoleName, PermissionAction[]>;
  authStatus: AuthStatus;
  /** True when the sign-in screen is showing because the session ran out. */
  sessionExpired: boolean;
  user: AuthUser | null;
  isAuthenticatedMode: boolean;
  impersonation: ImpersonationInfo | null;
  isImpersonating: boolean;
  stopImpersonation: () => Promise<void>;
  login: (email: string, password: string, rememberMe?: boolean) => Promise<AuthUser>;
  logout: () => Promise<void>;
  changePassword: (currentPassword: string, newPassword: string) => Promise<void>;
}

const SESSION_HINT_KEY = 'samsync_had_session';

interface InitialAuthResult {
  status: AuthStatus;
  user: AuthUser | null;
}

let initialAuthCheckPromise: Promise<InitialAuthResult> | null = null;

function setSessionHint(active: boolean): void {
  try {
    if (active) {
      window.sessionStorage.setItem(SESSION_HINT_KEY, '1');
    } else {
      window.sessionStorage.removeItem(SESSION_HINT_KEY);
    }
  } catch {
    // Ignore sessionStorage errors
  }
}

function getInitialAuthCheck(): Promise<InitialAuthResult> {
  if (!initialAuthCheckPromise) {
    initialAuthCheckPromise = (async () => {
      try {
        const prefetched = window.__SAMSYNC_AUTH_PREFETCH__;
        delete window.__SAMSYNC_AUTH_PREFETCH__;

        const res =
          (prefetched ? await prefetched : null) ??
          (await fetch('/api/auth/me', { credentials: 'include' }));

        if (res.ok) {
          const payload = (await res.json()) as AuthUser;
          const normalizedUser: AuthUser = {
            ...payload,
            role: normalizeRole(payload.role),
            impersonation: normalizeImpersonation(payload.impersonation),
          };
          const status: AuthStatus =
            normalizedUser.mode === 'local_demo' ? 'local_demo' : 'authenticated';
          setSessionHint(status === 'authenticated');
          return { status, user: normalizedUser };
        }

        if (res.status === 401) {
          setSessionHint(false);
          return { status: 'unauthenticated', user: null };
        }

        if (isLocalDevHost()) {
          setSessionHint(false);
          return { status: 'local_demo', user: null };
        }
        setSessionHint(false);
        return { status: res.status >= 500 ? 'unreachable' : 'unauthenticated', user: null };
      } catch {
        if (isLocalDevHost()) {
          setSessionHint(false);
          return { status: 'local_demo', user: null };
        }
        return { status: 'unreachable', user: null };
      }
    })();
  }
  return initialAuthCheckPromise;
}

const RoleContext = createContext<RoleContextValue | undefined>(undefined);

function normalizeImpersonation(raw: AuthUser['impersonation']): ImpersonationInfo | null {
  if (!raw || !raw.impersonatedByUserId) return null;
  return {
    ...raw,
    impersonatedByRole: normalizeRole(raw.impersonatedByRole),
  };
}

export const RoleProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [authStatus, setAuthStatus] = useState<AuthStatus>('loading');
  const [user, setUser] = useState<AuthUser | null>(null);
  const [sessionExpired, setSessionExpired] = useState(false);
  const [demoRole, setDemoRole] = useState<RoleName>('Admin');
  const [demoImpersonation, setDemoImpersonation] = useState<ImpersonationInfo | null>(null);
  const [demoImpersonatedUser, setDemoImpersonatedUser] = useState<AppUser | null>(null);

  useEffect(() => {
    let active = true;

    void getInitialAuthCheck().then((result) => {
      if (!active) return;
      // Covers a session that expired while the app was closed, and copies left by earlier versions
      if (result.status !== 'local_demo') clearCustomerData();
      setUser(result.user);
      setAuthStatus(result.status);
    });

    const onUnauthorized = () => {
      setSessionExpired(true);
      clearCustomerData();
      setUser(null);
      setDemoImpersonation(null);
      setDemoImpersonatedUser(null);
      setSessionHint(false);
      setAuthStatus((prev) => (prev === 'local_demo' ? 'local_demo' : 'unauthenticated'));
    };

    window.addEventListener('samsync:unauthorized', onUnauthorized);
    return () => {
      active = false;
      window.removeEventListener('samsync:unauthorized', onUnauthorized);
    };
  }, []);

  const login = useCallback(async (email: string, password: string, rememberMe = false): Promise<AuthUser> => {
    const res = await fetchWithTimeout('/api/auth/login', {
      method: 'POST',
      headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password, rememberMe }),
    });

    if (!res.ok) {
      const errBody = await res.json().catch(() => ({
        error: res.status >= 500 ? 'The server had a problem. Try again in a moment.' : 'Invalid email or password.',
      }));
      throw new Error(errBody.error || 'Sign-in failed.');
    }

    const payload = (await res.json()) as AuthUser;
    const normalizedUser: AuthUser = {
      ...payload,
      role: normalizeRole(payload.role),
      impersonation: normalizeImpersonation(payload.impersonation),
    };
    setUser(normalizedUser);
    setSessionExpired(false);
    setSessionHint(true);
    setAuthStatus('authenticated');
    return normalizedUser;
  }, []);

  const logout = useCallback(async () => {
    try {
      await fetch('/api/auth/logout', {
        method: 'POST',
        credentials: 'include',
        headers: { ...CSRF_HEADER },
      });
    } finally {
      clearCustomerData();
      setUser(null);
      setDemoImpersonation(null);
      setDemoImpersonatedUser(null);
      setSessionHint(false);
      setAuthStatus('unauthenticated');
    }
  }, []);

  const changePassword = useCallback(
    async (currentPassword: string, newPassword: string): Promise<void> => {
      const res = await fetchWithTimeout('/api/auth/change-password', {
        method: 'POST',
        headers: { ...CSRF_HEADER, 'Content-Type': 'application/json' },
        body: JSON.stringify({ currentPassword, newPassword }),
      });

      if (!res.ok) {
        const errBody = await res
          .json()
          .catch(() => ({ error: 'Unable to update password.' }));
        throw new Error(errBody.error || 'Unable to update password.');
      }

      setUser((prev) => (prev ? { ...prev, mustChangePassword: false } : prev));
    },
    []
  );

  const isAuthenticatedMode = authStatus === 'authenticated';
  const effectiveUserRole = isAuthenticatedMode && user ? user.role : demoRole;
  const role: RoleName =
    !isAuthenticatedMode && demoImpersonatedUser
      ? demoImpersonatedUser.role
      : effectiveUserRole;
  const impersonation: ImpersonationInfo | null = isAuthenticatedMode
    ? user?.impersonation ?? null
    : demoImpersonation;
  const isImpersonating = Boolean(impersonation);

  const stopImpersonation = useCallback(async (): Promise<void> => {
    if (isAuthenticatedMode) {
      const res = await fetch('/api/auth/impersonate/stop', {
        method: 'POST',
        credentials: 'include',
        headers: { ...CSRF_HEADER },
      });

      if (!res.ok) {
        const errBody = await res.json().catch(() => ({ error: 'Unable to stop impersonation.' }));
        throw new Error(errBody.error || 'Unable to stop impersonation.');
      }

      const payload = (await res.json()) as AuthUser;
      setUser({
        ...payload,
        role: normalizeRole(payload.role),
        impersonation: normalizeImpersonation(payload.impersonation),
      });
      return;
    }

    if (!demoImpersonation || !demoImpersonatedUser) return;

    if (isLocalDevHost()) {
      try {
        await fetch('/api/auth/impersonate/stop', {
          method: 'POST',
          credentials: 'include',
          headers: {
            ...CSRF_HEADER,
            'Content-Type': 'application/json',
            'X-Dev-Role': demoImpersonatedUser.role,
            'X-Dev-User': demoImpersonatedUser.email,
          },
          body: JSON.stringify({
            impersonationSessionId: demoImpersonation.impersonationSessionId,
            adminFullName: demoImpersonation.impersonatedByFullName,
            adminEmail: demoImpersonation.impersonatedByEmail,
            targetUserId: demoImpersonatedUser.id,
            targetFullName: demoImpersonatedUser.fullName,
            targetEmail: demoImpersonatedUser.email,
            targetRole: demoImpersonatedUser.role,
          }),
        });
      } catch {
        // Offline local_demo mode
      }
    }

    setDemoImpersonation(null);
    setDemoImpersonatedUser(null);
    setDemoRole('Admin');
  }, [demoImpersonatedUser, demoImpersonation, isAuthenticatedMode]);

  const setRole = useCallback(
    (nextRole: RoleName) => {
      if (authStatus === 'local_demo' && !demoImpersonation) {
        setDemoRole(nextRole);
      }
    },
    [authStatus, demoImpersonation]
  );

  const can = (action: PermissionAction) => ROLE_PERMISSIONS[role].includes(action);
  const currentUserName =
    !isAuthenticatedMode && demoImpersonatedUser
      ? demoImpersonatedUser.fullName
      : user?.fullName ?? ROLE_USER_NAMES[role];

  return (
    <RoleContext.Provider
      value={{
        role,
        setRole,
        currentUserName,
        can,
        roleMatrix: ROLE_PERMISSIONS,
        authStatus,
        sessionExpired,
        user,
        isAuthenticatedMode,
        impersonation,
        isImpersonating,
        stopImpersonation,
        login,
        logout,
        changePassword,
      }}
    >
      {children}
    </RoleContext.Provider>
  );
};

export function useRole(): RoleContextValue {
  const ctx = useContext(RoleContext);
  if (!ctx) throw new Error('useRole must be used within RoleProvider');
  return ctx;
}
