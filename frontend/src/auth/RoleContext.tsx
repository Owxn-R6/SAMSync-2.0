import React, { createContext, useContext, useState } from 'react';
import { RoleName } from '../types';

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
  Consultant: [
    'accounts:write',
    'consultancy:write',
    'documents:write',
    'bugs:write',
    'reporting:export',
  ],
  Support: ['accounts:write', 'cases:write', 'mappings:write', 'bugs:write', 'reporting:export'],
  CJT: ['consultancy:write', 'consultancy:finance', 'reporting:export'],
  ReadOnly: ['reporting:export'],
};

interface RoleContextValue {
  role: RoleName;
  setRole: (role: RoleName) => void;
  currentUserName: string;
  can: (action: PermissionAction) => boolean;
  roleMatrix: Record<RoleName, PermissionAction[]>;
}

const RoleContext = createContext<RoleContextValue | undefined>(undefined);

const USER_BY_ROLE: Record<RoleName, string> = {
  Admin: 'Owen Harrison (Admin)',
  Consultant: 'Alex Mercer (Consultant)',
  Support: 'Samira Patel (Support)',
  CJT: 'Jordan Blake (CJT)',
  ReadOnly: 'Morgan Reid (Read-Only)',
};

export const RoleProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [role, setRole] = useState<RoleName>('Admin');

  const can = (action: PermissionAction) => ROLE_PERMISSIONS[role].includes(action);

  return (
    <RoleContext.Provider
      value={{
        role,
        setRole,
        currentUserName: USER_BY_ROLE[role],
        can,
        roleMatrix: ROLE_PERMISSIONS,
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
