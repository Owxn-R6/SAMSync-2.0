import React, { useState } from 'react';
import { Cable, KeyRound, X, Zap } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { AccountOption, ConnectorCredentialsInput, ConnectorTestPreview, ConnectorTestResponse, PlatformConnection } from '../types';
import { AUTHORIZATION_CODE_AUTH_MODE } from '../utils/oauthSignIn';
import { NewCustomerForm } from './NewCustomerForm';
import { StepList } from './SnowAtlasParts';
import { baseUrlFor, DEMO_REGION, DEMO_TENANTS, demoDetails, PERMISSIONS, regionFor, SNOW_ATLAS_REGIONS, SnowAtlasStep, TEST_STEPS } from './snowAtlas';
import { mergeSlmMeta, parseSlmMeta, SLM_PERMISSIONS, SLM_REPORTING_DAYS, SLM_TEST_STEPS } from './snowSlm';
import { AUTH_NAMES, FIELD_NAMES, PlatformDef, SignInField, signInFields, needsCustomer, signInProblem, zoneFor } from './vendors';
import { Combobox } from '../components/Combobox';
import { confirmDialog } from '../utils/confirmDialog';

interface ConnectionFormProps {
  platform: PlatformDef;
  editing: PlatformConnection | null;
  accounts: AccountOption[];
  onToast: (msg: string, kind?: 'info' | 'error') => void;
  onPreview: (title: string, preview: ConnectorTestPreview) => void;
  // Something was saved, so the list needs loading again
  onChanged: () => Promise<void>;
  onClose: () => void;
}

const ALL_FIELDS = Object.keys(FIELD_NAMES) as SignInField[];
const PLAIN_FIELDS: SignInField[] = ['clientId', 'username'];
const OTHER_ZONE = 'other';
const NEW_CUSTOMER = 'new';

/**
 * Add or edit one platform's connection. Shows only what that platform needs; everything else is under Advanced.
 * Give it a new key for each connection: it reads its starting values once.
 */
export const ConnectionForm: React.FC<ConnectionFormProps> = ({ platform, editing, accounts, onToast, onPreview, onChanged, onClose }) => {
  const isAtlas = platform.type === 'SnowAtlas';
  const isSlm = platform.type === 'SnowSLM';
  const hasStepTest = isAtlas || isSlm;
  const [accountId, setAccountId] = useState(editing?.accountId ?? '');
  const [displayName, setDisplayName] = useState(editing?.displayName ?? '');
  const [baseUrl, setBaseUrl] = useState(editing?.baseUrl ?? platform.zones?.[0].baseUrl ?? platform.baseUrl ?? '');
  const [otherZone, setOtherZone] = useState(Boolean(platform.zones && editing && !zoneFor(editing.baseUrl)));
  const [atlasRegion, setAtlasRegion] = useState<string>((editing && regionFor(editing.baseUrl)) ?? SNOW_ATLAS_REGIONS[0][0]);
  const [tenant, setTenant] = useState(editing?.tenantOrSiteKey ?? '');
  const [authMode, setAuthMode] = useState(editing?.authMode ?? platform.authModes[0]);
  const [keyVaultSecretRef, setKeyVaultSecretRef] = useState(editing?.keyVaultSecretRef ?? '');
  const [rateLimitRpm, setRateLimitRpm] = useState(editing?.rateLimitRpm || 60);
  const [metadataJson, setMetadataJson] = useState(editing?.metadataJson || '{}');
  const [isSpeShared, setIsSpeShared] = useState(editing?.isSpeShared ?? false);
  const [isEnabled, setIsEnabled] = useState(editing?.isEnabled ?? true);
  const offerDefaults = !editing && !platform.signInOnly;
  const [createDefaults, setCreateDefaults] = useState(true);
  const [creds, setCreds] = useState<ConnectorCredentialsInput>({});
  const [hasSaved, setHasSaved] = useState(editing?.hasCredentials ?? false);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const [test, setTest] = useState<ConnectorTestResponse | null>(null);
  const [addingCustomer, setAddingCustomer] = useState(false);
  // Customers made here, until the page loads the list again
  const [added, setAdded] = useState<AccountOption[]>([]);
  const customers = [...accounts, ...added.filter((a) => !accounts.some((b) => b.id === a.id))];
  const customerNeeded = needsCustomer(platform, isSpeShared);

  const zone = platform.zones && !otherZone ? zoneFor(baseUrl) : null;
  const fields = signInFields(platform, authMode);
  const moreFields = isAtlas ? [] : ALL_FIELDS.filter((f) => !fields.includes(f));
  // A connection saved with another way to sign in keeps it on the list
  const authModes = platform.authModes.includes(authMode) ? platform.authModes : [...platform.authModes, authMode];
  const tenantBox = platform.tenant ?? (editing?.tenantOrSiteKey ? { label: 'Tenant or site key', required: false } : null);
  // A secret address: the host is all that's kept in the open. Empty until a whole one is typed.
  const originOf = (url = '') => (URL.canParse(url.trim()) ? new URL(url.trim()).origin : '');
  const address = isAtlas ? baseUrlFor(atlasRegion) : platform.secretUrl ? originOf(creds.apiKey) || baseUrl : baseUrl.trim();
  const setCred = (field: keyof ConnectorCredentialsInput, value: string) => setCreds((c) => ({ ...c, [field]: value }));

  const typedSignIn = (): ConnectorCredentialsInput | null => {
    const typed: ConnectorCredentialsInput = {};
    for (const [key, value] of Object.entries(creds) as [keyof ConnectorCredentialsInput, string][]) {
      if (value.trim()) typed[key] = value.trim();
    }
    if (Object.keys(typed).length === 0) return null;
    // Each Flexera region signs in at its own address, which is saved with the sign-in
    if (zone && authMode === 'OAuthClientCredentials' && !typed.tokenUrl) typed.tokenUrl = zone.tokenUrl;
    return typed;
  };

  // True when the form is ready to send; otherwise says what's wrong
  const ready = (typed: ConnectorCredentialsInput | null) => {
    const regionChanged = Boolean(platform.zones && editing && editing.baseUrl !== address);
    const problem = signInProblem(fields, platform.labels, typed, regionChanged, hasSaved);
    const noUrl = platform.secretUrl && !address ? 'Type the whole webhook address (https://...).' : null;
    if (problem || noUrl) onToast(problem ?? noUrl!, 'error');
    return !problem && !noUrl;
  };

  const shared = (credentials: ConnectorCredentialsInput | null) => ({
    platformType: platform.type,
    baseUrl: address,
    authMode: isAtlas ? 'OAuthClientCredentials' : authMode,
    tenantOrSiteKey: tenant.trim(),
    metadataJson,
    credentials,
  });

  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    const typed = typedSignIn();
    if (saving || !ready(typed)) return;
    if (customerNeeded && !accountId) {
      onToast('Pick the customer this connection belongs to.', 'error');
      return;
    }
    setSaving(true);
    try {
      const payload = {
        ...shared(typed),
        accountId: accountId || null,
        displayName,
        keyVaultSecretRef,
        isSpeShared,
        isEnabled,
        rateLimitRpm: Number(rateLimitRpm) || 60,
      };
      if (editing) {
        await adminApi.put(`/api/connections/${editing.id}`, payload);
        onToast(`Updated "${displayName}"`);
      } else {
        const res = await adminApi.post<{ defaultDatasets?: { created: string[]; skipped: string[] } }>('/api/connections', {
          ...payload,
          createDefaultDatasets: offerDefaults && createDefaults,
        });
        const sets = res.defaultDatasets;
        const made = sets?.created.length ? `, with data sets: ${sets.created.join(', ')}` : '';
        const skipped = sets?.skipped.length ? ` (the customer already has ${sets.skipped.join(', ')})` : '';
        onToast(`Added "${displayName}"${made}${skipped}`);
      }
      onClose();
      await onChanged();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Save failed.', 'error');
    } finally {
      setSaving(false);
    }
  };

  const runTest = async () => {
    if (!address && !platform.secretUrl) {
      onToast('Enter the address first.', 'error');
      return;
    }
    const typed = typedSignIn();
    if (!ready(typed)) return;
    setTesting(true);
    setTest(null);
    try {
      const res = await adminApi.post<ConnectorTestResponse>('/api/connections/test-draft', { ...shared(typed), connectionId: editing?.id ?? null });
      setTest(res);
      if (hasStepTest && res.preview) onPreview(displayName.trim() || 'new connection', res.preview);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'The test failed.', 'error');
    } finally {
      setTesting(false);
    }
  };

  const clearSignIn = async () => {
    if (!editing || !(await confirmDialog({ title: `Remove the saved sign-in for "${editing.displayName}"?`, confirmLabel: 'Remove' }))) return;
    try {
      await adminApi.del(`/api/connections/${editing.id}/credentials`);
      setHasSaved(false);
      setCreds({});
      onToast(`Removed the sign-in for "${editing.displayName}"`);
      await onChanged();
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : "Couldn't remove the sign-in.", 'error');
    }
  };

  const fillDemo = (key: string) => {
    const d = demoDetails(key);
    setTenant(d.tenantId);
    setCreds({ clientId: d.clientId, clientSecret: d.clientSecret });
    if (!displayName.trim()) setDisplayName(`Snow Atlas (${key}, made up)`);
  };

  const credBox = (f: SignInField) => (
    <div className="field" key={f}>
      <label htmlFor={`conn-${f}`}>{platform.labels?.[f] ?? FIELD_NAMES[f]}</label>
      <input
        id={`conn-${f}`}
        type={PLAIN_FIELDS.includes(f) ? 'text' : 'password'}
        autoComplete={PLAIN_FIELDS.includes(f) ? 'off' : 'new-password'}
        spellCheck={false}
        value={creds[f] ?? ''}
        onChange={(e) => setCred(f, e.target.value)}
        placeholder={hasSaved && fields.includes(f) ? 'Saved. Leave blank to keep' : ''}
      />
    </div>
  );

  const steps = hasStepTest ? ((test?.steps ?? []) as SnowAtlasStep[]) : [];
  const slmSettings = isSlm ? parseSlmMeta(metadataJson) : null;

  return (
    <div className="modal-backdrop">
      <div className="modal modal-wide" role="dialog" aria-modal="true" aria-labelledby="conn-title">
        <div className="modal-header">
          <h2 id="conn-title">
            <Cable size={16} style={{ verticalAlign: 'middle', marginRight: 8 }} />
            {editing ? `Edit ${editing.displayName}` : `Add a ${platform.name} connection`}
          </h2>
          <button type="button" className="btn btn-sm" onClick={onClose} aria-label="Close">
            <X size={14} />
          </button>
        </div>
        <form onSubmit={(e) => void save(e)}>
          <div className="form-grid">
            <div className="field">
              <label htmlFor="conn-name">Name</label>
              <input id="conn-name" type="text" required value={displayName} onChange={(e) => setDisplayName(e.target.value)} />
            </div>
            <div className="field">
              <label htmlFor="conn-account">Customer</label>
              <Combobox
                id="conn-account"
                required={customerNeeded}
                value={accountId}
                onChange={(e) => (e.target.value === NEW_CUSTOMER ? setAddingCustomer(true) : setAccountId(e.target.value))}
              >
                <option value="">{customerNeeded ? 'Pick a customer' : 'Shared, not one customer'}</option>
                <option value={NEW_CUSTOMER}>+ Create new customer…</option>
                {customers.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                    {a.code ? ` (${a.code})` : ''}
                  </option>
                ))}
              </Combobox>
            </div>
            {addingCustomer && (
              <NewCustomerForm
                accounts={customers}
                onCancel={() => setAddingCustomer(false)}
                onPicked={(account, isNew) => {
                  if (!customers.some((c) => c.id === account.id)) setAdded((list) => [...list, account]);
                  if (isNew) onToast(`Added the customer "${account.name}"`);
                  setAccountId(account.id);
                  setAddingCustomer(false);
                }}
              />
            )}

            {isAtlas && (
              <>
                <div className="field">
                  <label htmlFor="atlas-region">Region</label>
                  <Combobox id="atlas-region" value={atlasRegion} onChange={(e) => setAtlasRegion(e.target.value)}>
                    {SNOW_ATLAS_REGIONS.map(([r, n]) => (
                      <option key={r} value={r}>
                        {n} · {r}.snowsoftware.io
                      </option>
                    ))}
                    <option value={DEMO_REGION}>Made-up Snow Atlas (demo data)</option>
                  </Combobox>
                </div>
                <div className="field">
                  <label htmlFor="atlas-tenant">Tenant ID</label>
                  <input
                    id="atlas-tenant"
                    type="text"
                    required
                    autoComplete="off"
                    spellCheck={false}
                    value={tenant}
                    onChange={(e) => setTenant(e.target.value)}
                    placeholder="From Snow Atlas › Settings › Tenant"
                  />
                </div>
              </>
            )}

            {platform.zones && (
              <div className="field">
                <label htmlFor="conn-zone">Region</label>
                <Combobox
                  id="conn-zone"
                  value={zone?.key ?? OTHER_ZONE}
                  onChange={(e) => {
                    const next = platform.zones?.find((z) => z.key === e.target.value);
                    setOtherZone(!next);
                    if (next) setBaseUrl(next.baseUrl);
                  }}
                >
                  {platform.zones.map((z) => (
                    <option key={z.key} value={z.key}>
                      {z.name}
                    </option>
                  ))}
                  <option value={OTHER_ZONE}>Another address</option>
                </Combobox>
              </div>
            )}
            {!isAtlas && !zone && !platform.secretUrl && (
              <div className="field" style={{ gridColumn: '1 / -1' }}>
                <label htmlFor="conn-url">Address</label>
                <input
                  id="conn-url"
                  type="url"
                  required
                  value={baseUrl}
                  onChange={(e) => setBaseUrl(e.target.value)}
                  placeholder={platform.urlHint ?? platform.baseUrl ?? 'https://'}
                />
              </div>
            )}
            {!isAtlas && tenantBox && (
              <div className="field">
                <label htmlFor="conn-tenant">
                  {tenantBox.label}
                  {tenantBox.required ? '' : ' (optional)'}
                </label>
                <input id="conn-tenant" type="text" required={tenantBox.required} value={tenant} onChange={(e) => setTenant(e.target.value)} />
                {platform.tenant?.hint && <small className="field-hint">{platform.tenant.hint}</small>}
              </div>
            )}
          </div>

          {isAtlas && (
            <>
              <p className="atlas-hint">
                In the customer&apos;s Snow Atlas, go to <strong>Settings › Application registrations › New</strong>, give it the read
                permissions below, then copy its client ID and secret here. Only counts and statuses are kept, never device names or users.
              </p>
              <details className="atlas-more">
                <summary>Read permissions it needs</summary>
                <div className="atlas-perms">
                  {PERMISSIONS.map(([perm, what]) => (
                    <div key={perm}>
                      <code>{perm}</code> <small>{what}</small>
                    </div>
                  ))}
                </div>
              </details>
              {atlasRegion === DEMO_REGION && (
                <div className="atlas-demo">
                  <small>Fill in a made-up customer:</small>
                  {DEMO_TENANTS.map((k) => (
                    <button key={k} type="button" className="btn btn-sm" onClick={() => fillDemo(k)}>
                      {k}
                    </button>
                  ))}
                </div>
              )}
            </>
          )}

          {isSlm && slmSettings && (
            <>
              <p className="atlas-hint">
                Point this at your Snow License Manager 9 Web API (HTTPS). Private or on-premises demo hosts must be listed in{' '}
                <code>CONNECTOR_ALLOWED_PRIVATE_HOSTS</code> on the automation engine.
              </p>
              <details className="atlas-more">
                <summary>What the SLM API reads</summary>
                <div className="atlas-perms">
                  {SLM_PERMISSIONS.map(([perm, what]) => (
                    <div key={perm}>
                      <code>{perm}</code> <small>{what}</small>
                    </div>
                  ))}
                </div>
              </details>
              <div className="form-grid" style={{ marginTop: 12 }}>
                <div className="field">
                  <label htmlFor="slm-reporting-days">Reporting window</label>
                  <Combobox
                    id="slm-reporting-days"
                    value={String(slmSettings.reportingDays)}
                    onChange={(e) => setMetadataJson(mergeSlmMeta(metadataJson, { reportingDays: Number(e.target.value) || 7 }))}
                  >
                    {SLM_REPORTING_DAYS.map((d) => (
                      <option key={d} value={String(d)}>
                        Last {d} days
                      </option>
                    ))}
                  </Combobox>
                </div>
                <div className="field">
                  <label htmlFor="slm-target-pct">Check-in target (%)</label>
                  <input
                    id="slm-target-pct"
                    type="number"
                    min={1}
                    max={100}
                    value={slmSettings.targetPct}
                    onChange={(e) => {
                      const next = Math.min(100, Math.max(1, Number(e.target.value) || 70));
                      setMetadataJson(mergeSlmMeta(metadataJson, { targetPct: next }));
                    }}
                  />
                </div>
              </div>
              <label className="check-line" style={{ marginTop: 8 }}>
                <input
                  id="slm-read-licences"
                  type="checkbox"
                  checked={slmSettings.readLicences}
                  onChange={(e) => setMetadataJson(mergeSlmMeta(metadataJson, { readLicences: e.target.checked }))}
                />
                Read licences into customer products
              </label>
            </>
          )}

          <div className="modal-section">
            <div className="modal-section-title">
              <span>
                <KeyRound size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} />
                Sign-in
              </span>
              {editing && hasSaved && (
                <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <span className="pill pill-green">
                    Saved {editing.clientIdDisplay ?? ''} {editing.secretHint ?? ''}
                  </span>
                  <button type="button" className="btn btn-sm btn-danger" onClick={() => void clearSignIn()}>
                    Remove
                  </button>
                </div>
              )}
            </div>
            {platform.help && <p className="atlas-hint">{platform.help}</p>}
            <div className="form-grid">
              {!isAtlas && authModes.length > 1 && (
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label htmlFor="conn-auth">How it signs in</label>
                  <Combobox id="conn-auth" value={authMode} onChange={(e) => setAuthMode(e.target.value)}>
                    {authModes.map((m) => (
                      <option key={m} value={m}>
                        {AUTH_NAMES[m] ?? m}
                      </option>
                    ))}
                  </Combobox>
                  {authMode === AUTHORIZATION_CODE_AUTH_MODE && (
                    <small className="field-hint">
                      Save the client ID and secret, then use Sign in on the connection. The platform&apos;s OAuth app must list
                      this console&apos;s address ({window.location.origin}/) as its redirect URL.
                    </small>
                  )}
                </div>
              )}
              {fields.map(credBox)}
            </div>
            {fields.length > 0 && (
              <small className="field-hint">Kept in the secure store. Nobody can read it back, here or in the API.</small>
            )}
          </div>

          <div style={{ display: 'flex', gap: 18, marginTop: 12 }}>
            {(platform.spe || editing?.isSpeShared) && (
              <label className="check-line">
                <input type="checkbox" checked={isSpeShared} onChange={(e) => setIsSpeShared(e.target.checked)} />
                SPE, shared by several customers
              </label>
            )}
            <label className="check-line">
              <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />
              Switched on
            </label>
            {offerDefaults && (
              <label className="check-line">
                <input type="checkbox" checked={createDefaults} onChange={(e) => setCreateDefaults(e.target.checked)} />
                Create the default data sets
              </label>
            )}
          </div>

          {!isAtlas && (
            <details className="atlas-more">
              <summary>Advanced</summary>
              <div className="form-grid" style={{ marginTop: 10 }}>
                {moreFields.map(credBox)}
                <div className="field">
                  <label htmlFor="conn-token-url">Token address</label>
                  <input
                    id="conn-token-url"
                    type="url"
                    value={creds.tokenUrl ?? ''}
                    onChange={(e) => setCred('tokenUrl', e.target.value)}
                    placeholder={zone?.tokenUrl ?? 'https://idp.example.com/oauth/token'}
                  />
                </div>
                <div className="field">
                  <label htmlFor="conn-scope">Scope</label>
                  <input id="conn-scope" type="text" value={creds.scope ?? ''} onChange={(e) => setCred('scope', e.target.value)} />
                </div>
                <div className="field">
                  <label htmlFor="conn-kv">Key Vault secret name</label>
                  <input id="conn-kv" type="text" value={keyVaultSecretRef} onChange={(e) => setKeyVaultSecretRef(e.target.value)} />
                </div>
                <div className="field">
                  <label htmlFor="conn-rate">Most requests a minute</label>
                  <input
                    id="conn-rate"
                    type="number"
                    min={1}
                    max={6000}
                    value={rateLimitRpm}
                    onChange={(e) => setRateLimitRpm(Number(e.target.value) || 60)}
                  />
                </div>
                <div className="field" style={{ gridColumn: '1 / -1' }}>
                  <label htmlFor="conn-meta">Extra settings (JSON)</label>
                  <input id="conn-meta" type="text" className="mono" value={metadataJson} onChange={(e) => setMetadataJson(e.target.value)} />
                </div>
              </div>
            </details>
          )}

          {test && steps.length > 0 && (
            <StepList
              outcome={{ steps, succeeded: test.succeeded, message: test.message }}
              waitingSteps={isSlm ? SLM_TEST_STEPS : TEST_STEPS}
              verdictText={
                isSlm
                  ? {
                      ok: 'Everything the SLM health reading needs is there.',
                      part: "It connects, but something optional couldn't be read.",
                    }
                  : undefined
              }
            />
          )}
          {hasStepTest && test?.preview && (
            <button
              type="button"
              className="link-button"
              onClick={() => test.preview && onPreview(displayName.trim() || 'new connection', test.preview)}
            >
              <small>What it read</small>
            </button>
          )}
          {test && steps.length === 0 && (
            <div className={`banner ${test.succeeded ? 'banner-info' : 'banner-error'}`} style={{ marginTop: 14, marginBottom: 0 }} role="status">
              <strong>{test.succeeded ? 'It works.' : test.blockedBySsrf ? "That address isn't allowed." : "It didn't work."}</strong> {test.message}
            </div>
          )}

          <div className="modal-footer" style={{ justifyContent: 'space-between' }}>
            <button type="button" className="btn" disabled={testing} onClick={() => void runTest()}>
              <Zap size={13} />
              <span>{testing ? 'Testing…' : 'Test before saving'}</span>
            </button>
            <div style={{ display: 'flex', gap: 8 }}>
              <button type="button" className="btn" onClick={onClose}>
                Cancel
              </button>
              <button type="submit" className="btn btn-primary" disabled={saving}>
                {saving ? 'Saving…' : editing ? 'Save' : 'Add connection'}
              </button>
            </div>
          </div>
        </form>
      </div>
    </div>
  );
};
