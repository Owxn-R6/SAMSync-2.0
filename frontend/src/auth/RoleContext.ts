import { createContext, useContext } from 'react';
import type { AuthUser, ImpersonationInfo, RoleName } from '../types';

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
  /** Issue #654: raise a case from a consultancy project. */
  | 'cases:fromProject'
  | 'mappings:write'
  | 'users:manage'
  /** Issue #403: mass update from the list pages. Admins only; the API enforces it (BulkData policy). */
  | 'bulk:data'
  | 'dataquality:read'
  | 'escalations:read'
  | 'reporting:export'
  /** The quarterly management report: CJT, Leads and Admins. The API enforces it (QuarterlyRead policy). */
  | 'reporting:quarterly'
  | 'pages:edit'
  | 'automation:manage'
  | 'calendar:write'
  | 'calendar:manage'
  | 'releases:write'
  /** Issue #138: build and copy a customer mailing list. Admins only; the API enforces it (MailingListsExport policy). */
  | 'mailing:export';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated' | 'local_demo' | 'unreachable';

export interface RoleContextValue {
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

export const RoleContext = createContext<RoleContextValue | undefined>(undefined);

export function useRole(): RoleContextValue {
  const ctx = useContext(RoleContext);
  if (!ctx) throw new Error('useRole must be used within RoleProvider');
  return ctx;
}
