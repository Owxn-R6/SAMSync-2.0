// The vendors on the Connections page, the platforms inside each one, and what each platform's form asks for.
// TO ADD a platform: add it here, to ValidPlatformTypes in ConnectionsControllerBase.cs, to the CHECK list in a new db/ script,
// and register an adapter for it in ConnectorPlatformServiceCollectionExtensions.cs.
import { AccountOption, ConnectorCredentialsInput, PlatformConnection } from '../types';

export type SignInField = Exclude<keyof ConnectorCredentialsInput, 'tokenUrl' | 'scope'>;

// Flexera One and CCO have one address per region, and sign in at a different one (developer.flexera.com, Authentication)
export const FLEXERA_ZONES = [
  { key: 'eu', name: 'Europe', baseUrl: 'https://api.flexera.eu', tokenUrl: 'https://login.flexera.eu/oidc/token' },
  { key: 'com', name: 'North America', baseUrl: 'https://api.flexera.com', tokenUrl: 'https://login.flexera.com/oidc/token' },
  { key: 'au', name: 'Asia Pacific', baseUrl: 'https://api.flexera.au', tokenUrl: 'https://login.flexera.au/oidc/token' },
] as const;

export interface PlatformDef {
  type: string; // platform_type in the database
  slug: string;
  name: string;
  about: string;
  // Ways to sign in, the usual one first
  authModes: string[];
  zones?: typeof FLEXERA_ZONES;
  baseUrl?: string;
  urlHint?: string;
  tenant?: { label: string; required: boolean; hint?: string };
  spe?: boolean;
  // Belongs to one customer, so it can't be saved without one (unless ticked as SPE). KEEP IN STEP: CustomerOnlyPlatformTypes in ConnectionsController.cs
  perCustomer?: boolean;
  // Sign-in boxes, when they differ from the usual ones for the way it signs in
  fields?: SignInField[];
  labels?: Partial<Record<SignInField, string>>;
  help?: string;
  // The whole address is a secret (typed in the sign-in box); only its host is kept as the connection's address
  secretUrl?: boolean;
  // Its sign-in can be saved and tested, but nothing is read from it (SignInOnlyConnectorAdapters.cs), so it has no data tab
  signInOnly?: boolean;
}

// Sent in by their own scheduled job, never read by the poller. KEEP IN STEP: PushOnlyPlatforms in ConnectorDatasetCatalog.cs
export const JOB_FED_TYPES = ['flexeracommunity', 'flexeradocs'];

export interface VendorDef {
  slug: string;
  name: string;
  colour: string;
  platforms: PlatformDef[];
}

const EVERY_AUTH_MODE = ['OAuthClientCredentials', 'OAuthAuthorizationCode', 'BasicApiKey', 'BearerToken', 'ManagedIdentity', 'OBO', 'None'];

export const VENDORS: VendorDef[] = [
  {
    slug: 'flexera',
    name: 'Flexera',
    colour: '#3b9eff',
    platforms: [
      { type: 'SnowAtlas', slug: 'atlas', name: 'Snow Atlas', about: 'Cloud SAM, per customer', authModes: ['OAuthClientCredentials'], perCustomer: true },
      {
        type: 'SnowSLM',
        slug: 'slm',
        name: 'SLM / SPE',
        about: 'Snow License Manager, on site or shared',
        authModes: ['BasicApiKey', 'OAuthClientCredentials', 'BearerToken'],
        urlHint: 'https://slm.customer.com',
        tenant: {
          label: 'Customer ID (CID)',
          required: false,
          hint: 'Optional. Leave blank on Dedicated SLM to auto-detect, or on Shared SPE to poll every customer.',
        },
        spe: true,
        perCustomer: true,
        help: 'Use an SLM account with the API Users role (HTTP Basic). Only counts, scan dates, OS and agent versions are kept — never device names or usernames.',
      },
      {
        type: 'FlexeraCCO',
        slug: 'cco',
        name: 'CCO',
        about: 'Cloud Cost Optimization',
        perCustomer: true,
        authModes: ['OAuthClientCredentials'],
        zones: FLEXERA_ZONES,
        tenant: { label: 'Organisation ID', required: true, hint: 'The number after /orgs/ in the Flexera One address' },
        help: "Use a service account from the customer's Flexera One. Testing checks the sign-in only: nothing is read from CCO yet.",
        signInOnly: true,
      },
      {
        type: 'FlexeraOne',
        slug: 'one',
        name: 'Flexera One',
        about: 'The whole Flexera One sign-in',
        perCustomer: true,
        authModes: ['OAuthClientCredentials', 'BearerToken'],
        zones: FLEXERA_ZONES,
        tenant: { label: 'Organisation ID', required: true, hint: 'The number after /orgs/ in the Flexera One address' },
        help: "Use a service account from the customer's Flexera One.",
      },
      {
        // The same Flexera One connection, with a button of its own so people looking for IT Visibility find it. Comes after Flexera One, so areaOf still files the connection there
        type: 'FlexeraOne',
        slug: 'itv',
        name: 'IT Visibility',
        about: 'Inventory, through Flexera One',
        perCustomer: true,
        authModes: ['OAuthClientCredentials', 'BearerToken'],
        zones: FLEXERA_ZONES,
        tenant: { label: 'Organisation ID', required: true, hint: 'The number after /orgs/ in the Flexera One address' },
        help: 'IT Visibility signs in through Flexera One. A connection added here shows under Flexera One too, so add it once.',
      },
      {
        type: 'FlexeraCommunity',
        slug: 'cases',
        name: 'Support cases',
        about: 'Cases from the Flexera Community',
        authModes: ['BasicApiKey', 'None'],
        baseUrl: 'https://community.flexera.com',
        help: 'The Flexera case job signs in with this Flexera Community account and sends the cases in every 30 minutes.',
      },
      {
        type: 'FlexeraDocs',
        slug: 'release-notes',
        name: 'Release notes',
        about: 'From docs.flexera.com, no sign-in',
        authModes: ['None'],
        baseUrl: 'https://docs.flexera.com',
      },
    ],
  },
  {
    slug: 'xensam',
    name: 'Xensam',
    colour: '#a06bff',
    platforms: [
      {
        type: 'Xensam',
        slug: 'xensam',
        name: 'Xensam',
        about: 'Xupervisor, one connection per customer',
        perCustomer: true,
        authModes: ['BasicApiKey'],
        urlHint: 'https://customerapi.xupervisor.com:444',
        fields: ['username', 'password', 'apiKey'],
        labels: { username: 'API account email', password: 'API account password' },
        help: "Use a Xensam API account and the API key made from it. Testing checks the sign-in only: nothing is read from Xensam yet. Xensam may need to allow Sync's address first.",
        signInOnly: true,
      },
    ],
  },
  {
    slug: 'riverbed',
    name: 'Riverbed Aternity DEX',
    colour: '#1fc7b6',
    platforms: [
      {
        type: 'Aternity',
        slug: 'aternity',
        name: 'Aternity DEX',
        about: 'Device health and digital experience',
        authModes: ['BasicApiKey', 'OAuthClientCredentials', 'BearerToken'],
        urlHint: 'https://eu-odata.aternity.com',
        tenant: { label: 'Account name', required: false },
        help: 'Use an Aternity account with the OData REST API role. If it signs in with single sign-on, use its REST API password.',
      },
    ],
  },
  {
    slug: 'servicenow',
    name: 'ServiceNow',
    colour: '#62c462',
    platforms: [
      {
        type: 'ServiceNow',
        slug: 'servicenow',
        name: 'ServiceNow',
        about: 'Customers, contacts and cases',
        authModes: ['OAuthAuthorizationCode', 'OAuthClientCredentials', 'BasicApiKey'],
        urlHint: 'https://company.service-now.com',
      },
    ],
  },
  {
    slug: 'messaging',
    name: 'Email, alerts and AI',
    colour: '#e0609a',
    platforms: [
      {
        type: 'Smtp',
        slug: 'email',
        name: 'Email',
        about: 'The mail server notifications are sent through',
        authModes: ['BasicApiKey', 'None'],
        urlHint: 'smtp://smtp.example.com:587',
        tenant: { label: 'From address', required: true },
        help: 'The connection is encrypted with STARTTLS.',
        signInOnly: true,
      },
      {
        type: 'NotificationWebhook',
        slug: 'webhook',
        name: 'Chat alerts',
        about: 'A Teams or Slack incoming webhook',
        authModes: ['BasicApiKey'],
        fields: ['apiKey'],
        labels: { apiKey: 'Webhook address' },
        secretUrl: true,
        help: 'Testing posts a test message to the channel.',
        signInOnly: true,
      },
      {
        type: 'OutgoingWebhook',
        slug: 'outgoing-webhook',
        name: 'Outgoing webhook',
        about: 'An outside system that automation rules call',
        authModes: ['BasicApiKey'],
        fields: ['apiKey', 'clientSecret'],
        labels: { apiKey: 'Webhook address (https)', clientSecret: 'Signing secret' },
        secretUrl: true,
        help: 'Each call is signed: X-SAMSync-Signature is sha256= the HMAC-SHA256 of "timestamp.body" with the signing secret, and X-SAMSync-Timestamp is the timestamp. Testing sends a signed test call.',
        signInOnly: true,
      },
      {
        type: 'AzureOpenAI',
        slug: 'azure-openai',
        name: 'Azure OpenAI',
        about: 'AI case summaries',
        authModes: ['None'],
        urlHint: 'https://name.openai.azure.com',
        tenant: { label: 'Deployment name', required: true },
        help: "No key: the automation engine signs in with its managed identity, which needs the 'Cognitive Services OpenAI User' role on the resource.",
        signInOnly: true,
      },
    ],
  },
  {
    slug: 'other',
    name: 'Microsoft and other',
    colour: '#f0a030',
    platforms: [
      { type: 'MicrosoftGraph', slug: 'microsoft', name: 'Microsoft 365', about: 'People, through Microsoft Graph', authModes: EVERY_AUTH_MODE, baseUrl: 'https://graph.microsoft.com', tenant: { label: 'Tenant ID', required: false } },
      { type: 'CustomRest', slug: 'custom', name: 'Something else', about: 'Any other service with a REST API', authModes: EVERY_AUTH_MODE, urlHint: 'https://api.example.com', tenant: { label: 'Tenant or site key', required: false } },
    ],
  },
];

export const vendorBySlug = (slug: string | undefined) => VENDORS.find((v) => v.slug === slug) ?? null;

// The platform on show: the one in the address, or the only one a vendor has
export function platformFor(vendor: VendorDef | null, slug: string | undefined): PlatformDef | null {
  if (!vendor) return null;
  if (!slug) return vendor.platforms.length === 1 ? vendor.platforms[0] : null;
  return vendor.platforms.find((p) => p.slug === slug) ?? null;
}

export const isPlatform = (c: Pick<PlatformConnection, 'platformType'>, p: PlatformDef) => c.platformType.toLowerCase() === p.type.toLowerCase();

export const AUTH_NAMES: Record<string, string> = {
  OAuthClientCredentials: 'Client ID and secret',
  OAuthAuthorizationCode: 'Sign in as a user',
  BasicApiKey: 'Username and password',
  BearerToken: 'Token',
  ManagedIdentity: 'Managed identity',
  OBO: 'On behalf of a user',
  None: 'No sign-in',
};

export const FIELD_NAMES: Record<SignInField, string> = {
  clientId: 'Client ID',
  clientSecret: 'Client secret',
  username: 'Username',
  password: 'Password',
  apiKey: 'API key',
  bearerToken: 'Token',
};

export function signInFields(p: PlatformDef, authMode: string): SignInField[] {
  if (p.fields) return p.fields;
  switch (authMode) {
    case 'OAuthClientCredentials':
    case 'OAuthAuthorizationCode':
      return ['clientId', 'clientSecret'];
    case 'BasicApiKey':
      return ['username', 'password'];
    case 'BearerToken':
      return ['bearerToken'];
    default:
      return [];
  }
}

const cleanUrl = (url: string) => url.trim().replace(/\/+$/, '').toLowerCase();
export const zoneFor = (baseUrl: string) => FLEXERA_ZONES.find((z) => z.baseUrl === cleanUrl(baseUrl)) ?? null;

/**
 * Why the form can't be saved yet, or null. Saving a sign-in replaces the whole saved one (IConnectorSecretStore.SaveAsync), so
 * half of one would wipe the rest: it's all the boxes or none. A Flexera region's sign-in address is saved with the sign-in, so a new
 * region needs it typed again.
 */
export function signInProblem(
  fields: SignInField[],
  labels: PlatformDef['labels'],
  typed: ConnectorCredentialsInput | null,
  regionChanged: boolean,
  hasSaved: boolean
): string | null {
  // Advanced settings can hold other ways in (such as an API key alone), so only a half-filled usual set is a problem
  const missing = fields.filter((f) => !typed?.[f]);
  const names = (list: SignInField[]) => list.map((f) => labels?.[f] ?? FIELD_NAMES[f]).join(', ');
  const usual = fields.length - missing.length;
  if (typed && missing.length > 0 && (usual > 0 || !(typed.apiKey || typed.bearerToken || typed.clientSecret || typed.password))) {
    return hasSaved
      ? `Saving a sign-in replaces the whole saved one, so fill in all of it. Missing: ${names(missing)}.`
      : `Fill in the whole sign-in, or leave it blank for now. Missing: ${names(missing)}.`;
  }
  if (!typed && hasSaved && regionChanged && fields.length > 0) {
    return `The region changed, so type the sign-in again: ${names(fields)}.`;
  }
  return null;
}

export type ConnectionState = 'working' | 'failing' | 'no-sign-in' | 'untested' | 'off';

export function connectionState(c: PlatformConnection): ConnectionState {
  if (!c.isEnabled) return 'off';
  const test = (c.lastTestStatus ?? '').toLowerCase();
  if (c.circuitState === 'Open' || c.consecutiveFailures > 0 || test === 'failed' || test === 'blocked') return 'failing';
  if (!c.hasCredentials && c.authMode !== 'None') return 'no-sign-in';
  return test === 'succeeded' ? 'working' : 'untested';
}

export const STATE_TEXT: Record<ConnectionState, [string, string]> = {
  working: ['Working', 'pill-green'],
  failing: ['Not working', 'pill-red'],
  'no-sign-in': ['Needs a sign-in', 'pill-amber'],
  untested: ['Not tested yet', 'pill-muted'],
  off: ['Switched off', 'pill-muted'],
};

export interface Tally {
  total: number;
  attention: number;
}

export function tally(connections: PlatformConnection[], platforms: PlatformDef[]): Tally {
  const mine = connections.filter((c) => platforms.some((p) => isPlatform(c, p)));
  return { total: mine.length, attention: mine.filter((c) => ['failing', 'no-sign-in'].includes(connectionState(c))).length };
}

export const needsCustomer = (platform: PlatformDef, isSpeShared: boolean) => Boolean(platform.perCustomer) && !(platform.spe && isSpeShared);

// Lower case, no punctuation or company words, so "Contoso Ltd." and "contoso" are the same customer
const simplify = (name: string) =>
  name
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, ' ')
    .replace(/\b(the|ltd|limited|plc|inc|llc|group|uk|co|company)\b/g, ' ')
    .replace(/\s+/g, ' ')
    .trim();

const editDistance = (a: string, b: string) => {
  let prev = Array.from({ length: b.length + 1 }, (_, i) => i);
  for (let i = 1; i <= a.length; i++) {
    const row = [i];
    for (let j = 1; j <= b.length; j++) row[j] = Math.min(prev[j] + 1, row[j - 1] + 1, prev[j - 1] + (a[i - 1] === b[j - 1] ? 0 : 1));
    prev = row;
  }
  return prev[b.length];
};

/** Customers whose name is close to the one typed: the same once simplified, one inside the other, or a typo or two away. */
export const likelyDuplicates = (name: string, accounts: AccountOption[]) => {
  const typed = simplify(name);
  if (typed.length < 3) return [];
  return accounts.filter((a) => {
    const other = simplify(a.name);
    if (!other) return false;
    const contained = Math.min(other.length, typed.length) >= 4 && (other.includes(typed) || typed.includes(other));
    return other === typed || contained || editDistance(other, typed) <= (typed.length >= 8 ? 2 : 1);
  });
};
