// Issue #403: the fields an Admin can set on many records at once from a list page.
// KEEP IN STEP with AllowedFields in backend/SamSync.Api/Controllers/BulkUpdateController.cs, which refuses anything else.
import { BILLING_SCHEDULES, MANAGED_SERVICE_TYPES, PLATFORMS, PLATFORM_LOCATIONS } from './accountFieldOptions';
import type { OptionListName } from './optionLists';
import { INFLUENCE_LEVELS, STAKEHOLDER_ROLES } from './stakeholders';

export type BulkRecordType = 'accounts' | 'contacts' | 'consultancy' | 'cases';

export interface BulkField {
  key: string;
  label: string;
  /** A list to pick from, Yes/No, free text, or a person who can be assigned work (issue #486). */
  options: readonly string[] | 'yesno' | 'text' | 'people';
  /** Issue #488: the list admins edit, which replaces options once it has loaded. */
  list?: OptionListName;
  /** Free text typed ahead from the names in use at this address (issues #489, #535). */
  names?: string;
}

export const BULK_FIELDS: Record<BulkRecordType, readonly BulkField[]> = {
  accounts: [
    { key: 'platform', label: 'Platform', options: PLATFORMS },
    { key: 'platformLocation', label: 'Platform location', options: [...new Set(Object.values(PLATFORM_LOCATIONS).flat())] },
    { key: 'billingSchedule', label: 'Billing schedule', options: BILLING_SCHEDULES, list: 'BillingSchedule' },
    { key: 'managedServiceType', label: 'Managed service type', options: MANAGED_SERVICE_TYPES, list: 'ManagedServiceType' },
    { key: 'accountManager', label: 'Account manager', options: 'text', names: '/accounts/account-managers' },
    { key: 'itxmSpecialist', label: 'ITXM specialist', options: 'text', names: '/accounts/itxm-specialists' },
  ],
  contacts: [
    { key: 'accountPermission', label: 'Customer permission', options: ['Viewer', 'Viewer with reports', 'User', 'Administrator', 'System Administrator', 'Licensing Administrator'] },
    { key: 'stakeholderRole', label: 'Stakeholder role', options: STAKEHOLDER_ROLES },
    { key: 'influence', label: 'Influence', options: INFLUENCE_LEVELS },
  ],
  consultancy: [
    { key: 'status', label: 'Status', options: ['New', 'In Progress', 'Awaiting Sign-Off', 'Completed'] },
    { key: 'workType', label: 'Consultancy type', options: ['Healthcheck', 'Implementation', 'Migration', 'Scoping', 'Upgrade'] },
    { key: 'chargeable', label: 'Chargeable', options: 'yesno' },
    { key: 'invoiced', label: 'Invoiced', options: 'yesno' },
  ],
  cases: [
    { key: 'state', label: 'State', options: ['Open', 'Awaiting Customer', 'Resolved', 'Closed'] },
    { key: 'priority', label: 'Priority', options: ['P1', 'P2', 'P3', 'P4'] },
    { key: 'assignedUserId', label: 'Assigned to', options: 'people' },
  ],
};
