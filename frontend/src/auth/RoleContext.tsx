import React, { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { isLocalDevHost } from '../api/client';
import { AppUser, AuthUser, ImpersonationInfo, ImpersonationLogEntry, RoleName } from '../types';

export type PermissionAction =
  | 'accounts:write'
  | 'consultancy:write'
  | 'consultancy:finance'
  | 'documents:write'
  | 'cases:write'
  | 'mappings:write'
  | 'bugs:write'
  | 'users:manage'
  | 'reporting:export'
  | 'pages:edit'
  | 'automation:manage'
  | 'calendar:write'
  | 'calendar:manage';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated' | 'local_demo';

const ROLE_PERMISSIONS: Record<RoleName, PermissionAction[]> = {
  Admin: [
    'accounts:write',
    'consultancy:write',
    'consultancy:finance',
    'documents:write',
    'cases:write',
    'mappings:write',
    'bugs:write',
    'users:manage',
    'reporting:export',
    'pages:edit',
    'automation:manage',
    'calendar:write',
    'calendar:manage',
  ],
  Lead: [
    'accounts:write',
    'consultancy:write',
    'consultancy:finance',
    'documents:write',
    'cases:write',
    'mappings:write',
    'bugs:write',
    'reporting:export',
    'pages:edit',
    'automation:manage',
    'calendar:write',
    'calendar:manage',
  ],
  Consultant: [
    'accounts:write',
    'consultancy:write',
    'documents:write',
    'bugs:write',
    'reporting:export',
    'calendar:write',
  ],
  Support: [
    'accounts:write',
    'cases:write',
    'mappings:write',
    'bugs:write',
    'reporting:export',
    'calendar:write',
  ],
  CJT: ['consultancy:write', 'consultancy:finance', 'reporting:export', 'calendar:write'],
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
  user: AuthUser | null;
  isAuthenticatedMode: boolean;
  impersonation: ImpersonationInfo | null;
  isImpersonating: boolean;
  localImpersonationLogs: ImpersonationLogEntry[];
  startImpersonation: (targetUser: AppUser, reason?: string) => Promise<void>;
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
        return { status: 'unauthenticated', user: null };
      } catch {
        if (isLocalDevHost()) {
          setSessionHint(false);
          return { status: 'local_demo', user: null };
        }
        setSessionHint(false);
        return { status: 'unauthenticated', user: null };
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
  const [demoRole, setDemoRole] = useState<RoleName>('Admin');
  const [demoImpersonation, setDemoImpersonation] = useState<ImpersonationInfo | null>(null);
  const [demoImpersonatedUser, setDemoImpersonatedUser] = useState<AppUser | null>(null);
  const [localImpersonationLogs, setLocalImpersonationLogs] = useState<ImpersonationLogEntry[]>([]);

  useEffect(() => {
    let active = true;

    void getInitialAuthCheck().then((result) => {
      if (!active) return;
      setUser(result.user);
      setAuthStatus(result.status);
    });

    const onUnauthorized = () => {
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
    const res = await fetch('/api/auth/login', {
      method: 'POST',
      credentials: 'include',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email, password, rememberMe }),
    });

    if (!res.ok) {
      const errBody = await res.json().catch(() => ({ error: 'Invalid email or password.' }));
      throw new Error(errBody.error || 'Sign-in failed.');
    }

    const payload = (await res.json()) as AuthUser;
    const normalizedUser: AuthUser = {
      ...payload,
      role: normalizeRole(payload.role),
      impersonation: normalizeImpersonation(payload.impersonation),
    };
    setUser(normalizedUser);
    setSessionHint(true);
    setAuthStatus('authenticated');
    return normalizedUser;
  }, []);

  const logout = useCallback(async () => {
    try {
      await fetch('/api/auth/logout', {
        method: 'POST',
        credentials: 'include',
      });
    } finally {
      setUser(null);
      setDemoImpersonation(null);
      setDemoImpersonatedUser(null);
      setSessionHint(false);
      setAuthStatus('unauthenticated');
    }
  }, []);

  const changePassword = useCallback(
    async (currentPassword: string, newPassword: string): Promise<void> => {
      const res = await fetch('/api/auth/change-password', {
        method: 'POST',
        credentials: 'include',
        headers: { 'Content-Type': 'application/json' },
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

  const startImpersonation = useCallback(
    async (targetUser: AppUser, reason?: string): Promise<void> => {
      const trimmedReason = reason?.trim() || null;

      if (isAuthenticatedMode) {
        const res = await fetch('/api/auth/impersonate/start', {
          method: 'POST',
          credentials: 'include',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            targetUserId: targetUser.id,
            reason: trimmedReason,
          }),
        });

        if (!res.ok) {
          const errBody = await res.json().catch(() => ({ error: 'Unable to start impersonation.' }));
          throw new Error(errBody.error || 'Unable to start impersonation.');
        }

        const payload = (await res.json()) as AuthUser;
        setUser({
          ...payload,
          role: normalizeRole(payload.role),
          impersonation: normalizeImpersonation(payload.impersonation),
        });
        window.dispatchEvent(new CustomEvent('samsync:access-requests-updated'));
        return;
      }

      if (role !== 'Admin' || demoImpersonation) {
        throw new Error('Only an active Admin session can start user impersonation.');
      }

      const sessionId =
        typeof window.crypto?.randomUUID === 'function'
          ? window.crypto.randomUUID()
          : `imp-${Date.now()}`;
      const adminName = user?.fullName ?? ROLE_USER_NAMES.Admin;
      const adminEmail = user?.email ?? 'admin@softcat.com';
      const adminId = user?.id ?? 'usr-001';

      if (isLocalDevHost()) {
        try {
          await fetch('/api/auth/impersonate/start', {
            method: 'POST',
            credentials: 'include',
            headers: {
              'Content-Type': 'application/json',
              'X-Dev-Role': 'Admin',
              'X-Dev-User': adminEmail,
            },
            body: JSON.stringify({
              targetUserId: targetUser.id,
              reason: trimmedReason,
            }),
          });
        } catch {
          // Offline local_demo mode falls back to localImpersonationLogs
        }
      }

      const info: ImpersonationInfo = {
        impersonatedByUserId: adminId,
        impersonatedByEmail: adminEmail,
        impersonatedByFullName: adminName,
        impersonatedByRole: 'Admin',
        impersonationSessionId: sessionId,
      };
      setDemoImpersonation(info);
      setDemoImpersonatedUser(targetUser);
      setLocalImpersonationLogs((prev) => [
        {
          id: `imp-log-${Date.now()}-start`,
          action: 'ImpersonationStarted',
          impersonationSessionId: sessionId,
          adminUserId: adminId,
          adminFullName: adminName,
          adminEmail,
          targetUserId: targetUser.id,
          targetFullName: targetUser.fullName,
          targetEmail: targetUser.email,
          targetRole: targetUser.role,
          reason: trimmedReason,
          stopReason: null,
          occurredAt: new Date().toISOString(),
        },
        ...prev,
      ]);
    },
    [demoImpersonation, isAuthenticatedMode, role, user]
  );

  const stopImpersonation = useCallback(async (): Promise<void> => {
    if (isAuthenticatedMode) {
      const res = await fetch('/api/auth/impersonate/stop', {
        method: 'POST',
        credentials: 'include',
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
      window.dispatchEvent(new CustomEvent('samsync:access-requests-updated'));
      return;
    }

    if (!demoImpersonation || !demoImpersonatedUser) return;

    if (isLocalDevHost()) {
      try {
        await fetch('/api/auth/impersonate/stop', {
          method: 'POST',
          credentials: 'include',
          headers: {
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
        // Offline local_demo mode falls back to localImpersonationLogs
      }
    }

    setLocalImpersonationLogs((prev) => [
      {
        id: `imp-log-${Date.now()}-stop`,
        action: 'ImpersonationStopped',
        impersonationSessionId: demoImpersonation.impersonationSessionId,
        adminUserId: demoImpersonation.impersonatedByUserId,
        adminFullName: demoImpersonation.impersonatedByFullName,
        adminEmail: demoImpersonation.impersonatedByEmail,
        targetUserId: demoImpersonatedUser.id,
        targetFullName: demoImpersonatedUser.fullName,
        targetEmail: demoImpersonatedUser.email,
        targetRole: demoImpersonatedUser.role,
        reason: null,
        stopReason: 'ManualStop',
        occurredAt: new Date().toISOString(),
      },
      ...prev,
    ]);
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
        user,
        isAuthenticatedMode,
        impersonation,
        isImpersonating,
        localImpersonationLogs,
        startImpersonation,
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
