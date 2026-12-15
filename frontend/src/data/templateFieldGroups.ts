/**
 * Document template fields that have no other home in SAMSync. Each value is saved in
 * SamDocument.templateFields under the template tag name and printed as it is in the PDF.
 *
 * KEEP IN STEP: every tag here must be in TemplateFieldTags in
 * backend/SamSyncOrbit.Documents/DocumentTabContentProjector.cs (a backend test checks this).
 */
export type TemplateFieldKind = 'text' | 'number' | 'toggle' | 'select';

export interface TemplateField {
  tag: string;
  label: string;
  kind: TemplateFieldKind;
  options?: string[];
  placeholder?: string;
}

export interface TemplateFieldGroup {
  id: string;
  title: string;
  description?: string;
  fields: TemplateField[];
}

export const TOGGLE_ON = 'Enabled';
export const TOGGLE_OFF = 'Disabled';

const LOGGING_LEVELS = ['Error', 'Warning', 'Info', 'Debug', 'Verbose'];

export const SIM_CONFIG_GROUP: TemplateFieldGroup = {
  id: 'sim-config',
  title: 'SIM Server Configuration',
  description: 'Snow Integration Manager server settings for the buildsheet.',
  fields: [
    { tag: 'Document_SIMVersion', label: 'SIM Version', kind: 'text' },
    { tag: 'Document_AddressAndPort', label: 'Address & Port', kind: 'text', placeholder: 'sim.contoso.local:8080' },
    { tag: 'Document_Sitename', label: 'Site Name', kind: 'text' },
    { tag: 'Document_Domain', label: 'Domain', kind: 'text' },
    { tag: 'Document_Username', label: 'Username', kind: 'text' },
    { tag: 'Document_ProxyAddress', label: 'Proxy Address', kind: 'text' },
    { tag: 'Document_LoggingLevel', label: 'Logging Level', kind: 'select', options: LOGGING_LEVELS },
    { tag: 'Document_MaxFileSize', label: 'Max File Size', kind: 'text', placeholder: '10 MB' },
    { tag: 'Document_DeleteOldFiles', label: 'Delete Old Files', kind: 'text', placeholder: 'After 30 days' },
    { tag: 'Document_SchedulingAggregation', label: 'Scheduling & Aggregation', kind: 'text', placeholder: 'Daily 02:00' },
  ],
};

export const SUS_CONFIG_GROUP: TemplateFieldGroup = {
  id: 'sus-config',
  title: 'Snow Update Service',
  description: 'Snow Update Service (SUS) settings.',
  fields: [
    { tag: 'Document_SMACCAutoUpdates', label: 'SMACC Auto Updates', kind: 'toggle' },
    { tag: 'Document_SnowInventoryServerAutoUpdates', label: 'Snow Inventory Server Auto Updates', kind: 'toggle' },
    { tag: 'Document_SnowLicenseManagerAutoUpdates', label: 'Snow License Manager Auto Updates', kind: 'toggle' },
    { tag: 'Document_EnableSoftwareRecognitionUpdates', label: 'Enable Software Recognition Updates', kind: 'toggle' },
    { tag: 'Document_UseDefaultProxySettings', label: 'Use Default Proxy Settings', kind: 'toggle' },
    { tag: 'Document_UseOfflineMode', label: 'Use Offline Mode', kind: 'toggle' },
  ],
};

export const PRODUCT_UTILISATION_GROUP: TemplateFieldGroup = {
  id: 'product-utilisation',
  title: 'Snow Product Utilisation',
  description: 'Feature adoption: whether each feature is used, and how many items it holds.',
  fields: [
    { tag: 'Document_AllowlistedApplicationsUsage', label: 'Allowlisted Applications', kind: 'toggle' },
    { tag: 'Document_AllowlistedApplicationsUsageCount', label: 'Allowlisted Applications (count)', kind: 'number' },
    { tag: 'Document_DenylistedApplicationsUsage', label: 'Denylisted Applications', kind: 'toggle' },
    { tag: 'Document_DenylistedApplicationsUsageCount', label: 'Denylisted Applications (count)', kind: 'number' },
    { tag: 'Document_CloudApplicationMeteringUsage', label: 'Cloud Application Metering', kind: 'toggle' },
    { tag: 'Document_CloudApplicationMeteringUsageCount', label: 'Cloud Application Metering (count)', kind: 'number' },
    { tag: 'Document_CustomCompareValuesUsage', label: 'Custom Compare Values', kind: 'toggle' },
    { tag: 'Document_CustomCompareValuesUsageCount', label: 'Custom Compare Values (count)', kind: 'number' },
    { tag: 'Document_CustomObjectsUsage', label: 'Custom Objects', kind: 'toggle' },
    { tag: 'Document_CustomObjectsUsageCount', label: 'Custom Objects (count)', kind: 'number' },
    { tag: 'Document_NotificationsUsage', label: 'Notifications', kind: 'toggle' },
    { tag: 'Document_NotificationsUsageCount', label: 'Notifications (count)', kind: 'number' },
  ],
};

export const APPLICATIONS_LICENSES_GROUP: TemplateFieldGroup = {
  id: 'applications-licenses',
  title: 'Applications, Licenses & Agreements',
  fields: [
    { tag: 'Document_CompliantApplicationsCount', label: 'Compliant Applications', kind: 'number' },
    { tag: 'Document_OverLicensedApplicationsCount', label: 'Over-Licensed Applications', kind: 'number' },
    { tag: 'Document_UnderLicensedApplicationsCount', label: 'Under-Licensed Applications', kind: 'number' },
    { tag: 'Document_ApplicationsShownWithinPortalCount', label: 'Applications Shown Within Portal', kind: 'number' },
    { tag: 'Document_CloudBasedApplicationsCount', label: 'Cloud-Based Applications', kind: 'number' },
    { tag: 'Document_ApplicationsInstalledOnDenylistCount', label: 'Applications Installed on Denylist', kind: 'number' },
    { tag: 'Document_UniqueLicensesCount', label: 'Unique Licenses', kind: 'number' },
    { tag: 'Document_UniqueAgreementsCount', label: 'Unique Agreements', kind: 'number' },
    { tag: 'Document_ExpiredAgreementsCount', label: 'Expired Agreements', kind: 'number' },
  ],
};

export const INVENTORY_OVERVIEW_GROUP: TemplateFieldGroup = {
  id: 'inventory-overview',
  title: 'Inventoried Device Overview',
  description: 'Inventoried devices come from the Customer Overview tab.',
  fields: [
    { tag: 'Document_NonInventoriedDevicesCount', label: 'Non-Inventoried Devices', kind: 'number' },
    { tag: 'Document_InventoriedVirtualMachinesCount', label: 'Inventoried Virtual Machines', kind: 'number' },
    { tag: 'Document_NotInventoriedVirtualMachinesCount', label: 'Not Inventoried Virtual Machines', kind: 'number' },
    { tag: 'Document_InventoriedDataCentresCount', label: 'Inventoried Datacentres', kind: 'number' },
    { tag: 'Document_OutOfSupportOperatingSystemsCount', label: 'Out-of-Support Operating Systems', kind: 'number' },
  ],
};

export const SMACC_DATACENTRE_GROUP: TemplateFieldGroup = {
  id: 'smacc-datacentres',
  title: 'Datacentres',
  fields: [
    { tag: 'SLM_AutoGenerateDatacenters', label: 'Auto-Generate Datacenters', kind: 'toggle' },
    { tag: 'SLM_MinimumHostsToAutoGenerateAsDataCentre', label: 'Minimum Hosts to Auto-Generate a Datacentre', kind: 'number' },
  ],
};

export const ATLAS_EXTRA_GROUP: TemplateFieldGroup = {
  id: 'atlas-extra',
  title: 'More Atlas Settings',
  fields: [
    { tag: 'Atlas_DataVisibilityBasedOnOrgStructure', label: 'Data Visibility Based on Org Structure', kind: 'toggle' },
    { tag: 'Atlas_DeviceQuarantineDeleteDays', label: 'Device Quarantine Delete Days', kind: 'number' },
    { tag: 'Atlas_RemoteDeviceQuarantineDays', label: 'Remote Device Quarantine Days', kind: 'number' },
    { tag: 'Atlas_RemoteDeviceQuarantineDelete', label: 'Remote Device Quarantine Delete', kind: 'toggle' },
    { tag: 'Atlas_RemoteDeviceDeleteDays', label: 'Remote Device Delete Days', kind: 'number' },
    { tag: 'Atlas_EnableAnonymousUserManagement', label: 'Enable Anonymous User Management', kind: 'toggle' },
    { tag: 'Atlas_UserAccountExclusions', label: 'User Account Exclusions', kind: 'text', placeholder: 'Service accounts excluded' },
    { tag: 'Atlas_ExcludeMostFrequentUser', label: 'Exclude Most Frequent User', kind: 'toggle' },
    { tag: 'Atlas_ExcludeMostRecentUser', label: 'Exclude Most Recent User', kind: 'toggle' },
    { tag: 'Atlas_HistoricUserLoginDataRetentionPeriod', label: 'Historic User Login Data Retention Period', kind: 'text', placeholder: '12 months' },
    { tag: 'Atlas_EnableAllowListApplications', label: 'Enable AllowList Applications', kind: 'toggle' },
  ],
};

export const SIGNOFF_EXTRA_GROUP: TemplateFieldGroup = {
  id: 'signoff-extra',
  title: 'Delivery Dates',
  fields: [{ tag: 'Document_DatesActual', label: 'Actual Dates', kind: 'text', placeholder: '3-5 November 2026' }],
};

export const ALL_TEMPLATE_FIELD_GROUPS: TemplateFieldGroup[] = [
  SIGNOFF_EXTRA_GROUP,
  SMACC_DATACENTRE_GROUP,
  ATLAS_EXTRA_GROUP,
  SIM_CONFIG_GROUP,
  SUS_CONFIG_GROUP,
  PRODUCT_UTILISATION_GROUP,
  APPLICATIONS_LICENSES_GROUP,
  INVENTORY_OVERVIEW_GROUP,
];
