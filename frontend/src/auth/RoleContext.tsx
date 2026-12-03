import React, { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { isLocalDevHost } from '../api/client';
import { AuthUser, RoleName } from '../types';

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
  | 'pages:edit';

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
  ],
  Consultant: [
    'accounts:write',
    'consultancy:write',
    'documents:write',
    'bugs:write',
    'reporting:export',
  ],
  Support: [
    'accounts:write',
    'cases:write',
    'mappings:write',
    'bugs:write',
    'reporting:export',
  ],
  CJT: ['consultancy:write', 'consultancy:finance', 'reporting:export'],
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
  login: (email: string, password: string, rememberMe?: boolean) => Promise<AuthUser>;
  logout: () => Promise<void>;
  changePassword: (currentPassword: string, newPassword: string) => Promise<void>;
}

const RoleContext = createContext<RoleContextValue | undefined>(undefined);

export const RoleProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [authStatus, setAuthStatus] = useState<AuthStatus>('loading');
  const [user, setUser] = useState<AuthUser | null>(null);
  const [demoRole, setDemoRole] = useState<RoleName>('Admin');

  useEffect(() => {
    let active = true;

    const loadSession = async () => {
      try {
        const res = await fetch('/api/auth/me', { credentials: 'include' });
        if (!active) return;

        if (res.ok) {
          const payload = (await res.json()) as AuthUser;
          const normalizedUser: AuthUser = {
            ...payload,
            role: normalizeRole(payload.role),
          };
          setUser(normalizedUser);
          setAuthStatus(normalizedUser.mode === 'local_demo' ? 'local_demo' : 'authenticated');
          return;
        }

        if (res.status === 401) {
          setUser(null);
          setAuthStatus('unauthenticated');
          return;
        }

        if (isLocalDevHost()) {
          setUser(null);
          setAuthStatus('local_demo');
        } else {
          setUser(null);
          setAuthStatus('unauthenticated');
        }
      } catch {
        if (!active) return;
        if (isLocalDevHost()) {
          setUser(null);
          setAuthStatus('local_demo');
        } else {
          setUser(null);
          setAuthStatus('unauthenticated');
        }
      }
    };

    void loadSession();

    const onUnauthorized = () => {
      setUser(null);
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
    };
    setUser(normalizedUser);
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
  const role: RoleName = isAuthenticatedMode && user ? user.role : demoRole;

  const setRole = useCallback(
    (nextRole: RoleName) => {
      if (authStatus === 'local_demo') {
        setDemoRole(nextRole);
      }
    },
    [authStatus]
  );

  const can = (action: PermissionAction) => ROLE_PERMISSIONS[role].includes(action);
  const currentUserName = user?.fullName ?? ROLE_USER_NAMES[role];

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
