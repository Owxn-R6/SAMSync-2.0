import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { PlatformConnection } from '../types';
import { ConnectionForm } from './ConnectionForm';
import { PlatformDoors, VendorDoors } from './VendorCards';
import { connectionState, platformFor, PlatformDef, signInFields, signInProblem, tally, vendorBySlug, VENDORS, zoneFor } from './vendors';

const platforms = VENDORS.flatMap((v) => v.platforms);
const def = (type: string) => platforms.find((p) => p.type === type) as PlatformDef;
const conn = (over: Partial<PlatformConnection>) =>
  ({
    id: 'c1',
    platformType: 'SnowAtlas',
    displayName: 'Test',
    baseUrl: 'https://uksouth.snowsoftware.io',
    tenantOrSiteKey: '',
    authMode: 'OAuthClientCredentials',
    isEnabled: true,
    hasCredentials: true,
    circuitState: 'Closed',
    consecutiveFailures: 0,
    lastTestStatus: 'Succeeded',
    ...over,
  }) as PlatformConnection;

const noop = () => undefined;
const form = (type: string, editing: PlatformConnection | null = null) =>
  renderToStaticMarkup(
    <ConnectionForm platform={def(type)} editing={editing} accounts={[]} onToast={noop} onPreview={noop} onChanged={async () => undefined} onClose={noop} />
  );

describe('vendors', () => {
  // KEEP IN STEP: ValidPlatformTypes in backend/Admin.Api/Controllers/ConnectionsControllerBase.cs. A platform missing here can't be reached
  it('gives every platform the API accepts exactly one place', () => {
    expect(platforms.map((p) => p.type).sort()).toEqual(
      ['Aternity', 'CustomRest', 'FlexeraCCO', 'FlexeraCommunity', 'FlexeraDocs', 'FlexeraOne', 'MicrosoftGraph', 'ServiceNow', 'SnowAtlas', 'SnowSLM', 'Xensam', 'Smtp', 'NotificationWebhook', 'AzureOpenAI', 'OutgoingWebhook'].sort()
    );
  });

  it('opens a vendor with one platform straight on it, and lists the rest', () => {
    expect(platformFor(vendorBySlug('xensam'), undefined)?.type).toBe('Xensam');
    expect(platformFor(vendorBySlug('servicenow'), undefined)?.type).toBe('ServiceNow');
    expect(platformFor(vendorBySlug('flexera'), undefined)).toBeNull();
    expect(platformFor(vendorBySlug('flexera'), 'cco')?.type).toBe('FlexeraCCO');
    expect(platformFor(vendorBySlug('flexera'), 'nope')).toBeNull();
    expect(vendorBySlug('nope')).toBeNull();
  });

  it('asks for the webhook address as a secret, not as the connection address', () => {
    const html = form('NotificationWebhook');
    expect(html).not.toContain('id="conn-url"');
    expect(html).toMatch(/id="conn-apiKey" type="password"/);
  });

  it('says how a connection is doing in one word', () => {
    expect(connectionState(conn({}))).toBe('working');
    expect(connectionState(conn({ lastTestStatus: null }))).toBe('untested');
    expect(connectionState(conn({ hasCredentials: false }))).toBe('no-sign-in');
    expect(connectionState(conn({ hasCredentials: false, authMode: 'None' }))).toBe('working');
    expect(connectionState(conn({ circuitState: 'Open' }))).toBe('failing');
    expect(connectionState(conn({ circuitState: 'Open', isEnabled: false }))).toBe('off');
  });

  it('counts only its own platforms', () => {
    const list = [conn({}), conn({ platformType: 'SnowSLM', lastTestStatus: 'Failed' }), conn({ platformType: 'ServiceNow' })];
    expect(tally(list, vendorBySlug('flexera')!.platforms)).toEqual({ total: 2, attention: 1 });
  });

  it('knows a Flexera region by its address', () => {
    expect(zoneFor('https://api.flexera.eu/')?.key).toBe('eu');
    expect(zoneFor('https://api.flexera.eu.example.com')).toBeNull();
  });
});

describe('signInProblem', () => {
  const two = signInFields(def('FlexeraCCO'), 'OAuthClientCredentials');

  it('refuses half a sign-in, which would wipe the saved half', () => {
    expect(signInProblem(two, undefined, { clientSecret: 'x' }, false, true)).toContain('Client ID');
    expect(signInProblem(two, undefined, { tokenUrl: 'https://a.example' }, false, true)).toContain('Client secret');
    expect(signInProblem(two, undefined, { clientId: 'a', clientSecret: 'x' }, false, true)).toBeNull();
  });

  it('lets a blank sign-in keep the saved one, unless the region changed', () => {
    expect(signInProblem(two, undefined, null, false, true)).toBeNull();
    expect(signInProblem(two, undefined, null, true, true)).toContain('region changed');
    expect(signInProblem(two, undefined, null, true, false)).toBeNull();
  });

  it('allows an API key on its own from Advanced', () => {
    expect(signInProblem(signInFields(def('SnowSLM'), 'BasicApiKey'), undefined, { apiKey: 'k' }, false, false)).toBeNull();
  });
});

describe('the buttons and the form', () => {
  it('links each vendor and platform to its page', () => {
    const top = renderToStaticMarkup(<MemoryRouter><VendorDoors connections={[conn({ lastTestStatus: 'Failed' })]} state="ready" /></MemoryRouter>);
    for (const v of VENDORS) expect(top).toContain(`href="/connections/${v.slug}"`);
    expect(top).toContain('<strong>1</strong> of 1 connection needs attention');
    const flexera = renderToStaticMarkup(<MemoryRouter><PlatformDoors vendor={vendorBySlug('flexera')!} connections={[]} state="ready" /></MemoryRouter>);
    for (const slug of ['atlas', 'slm', 'cco', 'one']) expect(flexera).toContain(`href="/connections/flexera/${slug}"`);
  });

  it("doesn't call a failed load an empty vendor", () => {
    const top = renderToStaticMarkup(<MemoryRouter><VendorDoors connections={[]} state="failed" /></MemoryRouter>);
    expect(top).not.toContain('No connections yet');
  });

  it('asks only for what the platform needs', () => {
    const xensam = form('Xensam');
    expect(xensam).toContain('API account email');
    expect(xensam).not.toContain('How it signs in');
    const cco = form('FlexeraCCO');
    expect(cco).toContain('Europe');
    expect(cco).toContain('Organisation ID');
    expect(cco).not.toContain('id="conn-url"');
    expect(form('SnowAtlas')).toContain('id="atlas-region"');
  });

  it('keeps an old address and way of signing in when editing', () => {
    const html = form('FlexeraOne', conn({ platformType: 'FlexeraOne', baseUrl: 'https://old.example.com/v1', authMode: 'BasicApiKey' }));
    expect(html).toContain('https://old.example.com/v1');
    expect(html).toContain('Username and password');
  });
});
