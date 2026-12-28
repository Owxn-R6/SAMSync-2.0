import type { PermissionAction } from '../auth/RoleContext';

/** What a role needs to be offered a page, in both the menu and Ctrl+K. A page that isn't here is offered to everyone. */
const NEEDS: Record<string, PermissionAction> = {
  '/mappings': 'mappings:write',
  '/data-quality': 'dataquality:read',
  '/mailing-list': 'mailing:export',
  '/calendar-admin': 'calendar:manage',
  '/reporting?tab=escalations': 'escalations:read',
};

export const offersPage = (can: (action: PermissionAction) => boolean, to: string): boolean =>
  !NEEDS[to] || can(NEEDS[to]);
