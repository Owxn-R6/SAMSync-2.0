import React, { useEffect, useRef, useState } from 'react';
import { Navigate } from 'react-router-dom';
import { Copy, Mail } from 'lucide-react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { EmailDraftModal } from '../components/EmailDraftModal';
import { Combobox } from '../components/Combobox';
import { useToast } from '../context/ToastContext';
import { localDate } from '../utils/localDate';

interface Preview {
  recipients: { contactId: string; name: string; email: string; accountName: string; platform?: string }[];
  excluded: { contactId: string; name: string; accountName: string; reason: string }[];
  maxRecipients: number;
}

interface FilterOptions {
  platforms: string[];
  agentVersions: string[];
  platformLocations: string[];
  customerTypes: string[];
}

const EMPTY_OPTIONS: FilterOptions = {
  platforms: [],
  agentVersions: [],
  platformLocations: [],
  customerTypes: [],
};

interface Exported {
  count: number;
  bcc: string;
  unsubscribeUrl: string;
}

// Issue #138: build a list of customer contacts to email from your own mail client. Sync never sends it.
export const MailingListPage: React.FC = () => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const canExport = can('mailing:export');
  const [search, setSearch] = useState('');
  const [leadOnly, setLeadOnly] = useState(false);
  const [platform, setPlatform] = useState('');
  const [agentVersion, setAgentVersion] = useState('');
  const [platformLocation, setPlatformLocation] = useState('');
  const [customerType, setCustomerType] = useState('');
  const [managedServiceOnly, setManagedServiceOnly] = useState(false);
  const [options, setOptions] = useState<FilterOptions>(EMPTY_OPTIONS);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [exported, setExported] = useState<Exported | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [draftOpen, setDraftOpen] = useState(false);
  // Bumped when the boxes change, so an answer for the old ones is ignored
  const filterVersion = useRef(0);

  useEffect(() => {
    if (!canExport) return;
    let cancelled = false;
    apiJson<Partial<FilterOptions>>('/mailing-list/filters', role)
      .then((d) => {
        if (cancelled || !d) return;
        setOptions({
          platforms: Array.isArray(d.platforms) ? d.platforms : [],
          agentVersions: Array.isArray(d.agentVersions) ? d.agentVersions : [],
          platformLocations: Array.isArray(d.platformLocations) ? d.platformLocations : [],
          customerTypes: Array.isArray(d.customerTypes) ? d.customerTypes : [],
        });
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [canExport, role]);

  if (!canExport) return <Navigate to="/" replace />;

  const currentFilter = () => ({
    search,
    leadOnly,
    platform: platform || null,
    agentVersion: agentVersion || null,
    platformLocation: platformLocation || null,
    customerType: customerType || null,
    managedServiceOnly,
  });

  const run = async <T,>(path: string, done: (r: T) => void, body = currentFilter()) => {
    setBusy(true);
    setError('');
    const version = filterVersion.current;
    try {
      const result = await apiJson<T>(path, role, { method: 'POST', body });
      if (version === filterVersion.current) done(result);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Unknown error');
    } finally {
      setBusy(false);
    }
  };

  const hasFilters = Boolean(
    search || leadOnly || platform || agentVersion || platformLocation || customerType || managedServiceOnly
  );

  // The BCC list is built from the boxes as they are now, so a list shown for different boxes is put away
  const putAway = () => {
    filterVersion.current += 1;
    setPreview(null);
    setExported(null);
  };

  const clearFilters = () => {
    setSearch('');
    setLeadOnly(false);
    setPlatform('');
    setAgentVersion('');
    setPlatformLocation('');
    setCustomerType('');
    setManagedServiceOnly(false);
    setExported(null);
    if (preview) {
      void run<Preview>('/mailing-list/preview', setPreview, {
        search: '',
        leadOnly: false,
        platform: null,
        agentVersion: null,
        platformLocation: null,
        customerType: null,
        managedServiceOnly: false,
      });
    }
  };

  const copy = async (value: string, what: string) => {
    try {
      await navigator.clipboard.writeText(value);
      showToast(`Copied the ${what}`);
    } catch {
      showToast('Could not copy. Select the text and copy it by hand.', 'error');
    }
  };

  const selectFilters = [
    { id: 'mailing-platform', label: 'Platform', value: platform, set: setPlatform, items: options.platforms },
    { id: 'mailing-agent-version', label: 'Agent version', value: agentVersion, set: setAgentVersion, items: options.agentVersions },
    { id: 'mailing-location', label: 'Location', value: platformLocation, set: setPlatformLocation, items: options.platformLocations },
    { id: 'mailing-customer-type', label: 'Customer type', value: customerType, set: setCustomerType, items: options.customerTypes },
  ];

  const tooMany = preview ? preview.recipients.length > preview.maxRecipients : false;
  const singleRecipient = preview?.recipients.length === 1 ? preview.recipients[0] : undefined;

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Mailing list</h1>
          <p className="page-desc">
            Pick customer contacts to email from your own mail client. Sync doesn&apos;t send anything. People who unsubscribed are always left out.
          </p>
        </div>
        <button type="button" className="btn" onClick={() => setDraftOpen(true)}>
          <Mail size={14} aria-hidden="true" /> Email draft
        </button>
      </div>

      {draftOpen && (
        <EmailDraftModal
          mailingRecipients={preview?.recipients}
          context={{
            date: localDate(),
            customerName: singleRecipient?.accountName,
            contactName: singleRecipient?.name,
          }}
          onClose={() => setDraftOpen(false)}
        />
      )}

      <form
        className="card"
        onSubmit={(e) => {
          e.preventDefault();
          setExported(null);
          void run<Preview>('/mailing-list/preview', setPreview);
        }}
      >
        <div className="card-body" style={{ display: 'flex', gap: 12, alignItems: 'flex-end', flexWrap: 'wrap' }}>
          <div className="form-group">
            <label htmlFor="mailing-search">Contact, email or customer</label>
            <input
              id="mailing-search"
              className="input"
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                putAway();
              }}
            />
          </div>
          {selectFilters.map((f) => (
            <div key={f.id} className="form-group">
              <label htmlFor={f.id}>{f.label}</label>
              <Combobox
                id={f.id}
                className="select"
                aria-label={f.label}
                disabled={f.items.length === 0}
                value={f.value}
                onChange={(e) => {
                  f.set(e.target.value);
                  putAway();
                }}
              >
                <option value="">All</option>
                {f.items.map((item) => (
                  <option key={item} value={item}>
                    {item}
                  </option>
                ))}
              </Combobox>
            </div>
          ))}
          <label htmlFor="mailing-lead-only" style={{ display: 'flex', alignItems: 'center', gap: 6, height: 36 }}>
            <input
              id="mailing-lead-only"
              type="checkbox"
              checked={leadOnly}
              onChange={(e) => {
                setLeadOnly(e.target.checked);
                putAway();
              }}
            />{' '}
            Lead contacts only
          </label>
          <label htmlFor="mailing-managed-only" style={{ display: 'flex', alignItems: 'center', gap: 6, height: 36 }}>
            <input
              id="mailing-managed-only"
              type="checkbox"
              checked={managedServiceOnly}
              onChange={(e) => {
                setManagedServiceOnly(e.target.checked);
                putAway();
              }}
            />{' '}
            Managed service only
          </label>
          <button type="submit" className="btn btn-primary" disabled={busy}>
            Show list
          </button>
          <button type="button" className="btn" disabled={!hasFilters || busy} onClick={clearFilters}>
            Clear filters
          </button>
        </div>
      </form>

      {error && (
        <div className="empty-state" role="alert">
          <p>{error}</p>
        </div>
      )}

      {preview && (
        <div className="card">
          <div className="card-body">
            <h2>
              {preview.recipients.length} {preview.recipients.length === 1 ? 'person' : 'people'} to email
            </h2>
            {tooMany && (
              <p role="alert">
                That&apos;s more than {preview.maxRecipients}. Narrow the list before you copy it.
              </p>
            )}
            {preview.recipients.length > 0 && !tooMany && !exported && (
              <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void run<Exported>('/mailing-list/export', setExported)}>
                Get the BCC list
              </button>
            )}
            {exported && (
              <div>
                <p>
                  Paste these {exported.count} addresses into <strong>BCC</strong>, never To or Cc, so nobody sees anyone else&apos;s address.
                </p>
                <label htmlFor="mailing-bcc">BCC addresses</label>
                <textarea id="mailing-bcc" className="input" readOnly rows={4} value={exported.bcc} />
                <button type="button" className="btn" onClick={() => void copy(exported.bcc, 'BCC addresses')}>
                  <Copy size={14} aria-hidden="true" /> Copy addresses
                </button>
                <p>Put this unsubscribe link in the message. It works for everyone on this list and needs no sign-in.</p>
                <label htmlFor="mailing-unsubscribe">Unsubscribe link</label>
                <input id="mailing-unsubscribe" className="input" readOnly value={exported.unsubscribeUrl} />
                <button type="button" className="btn" onClick={() => void copy(exported.unsubscribeUrl, 'unsubscribe link')}>
                  <Copy size={14} aria-hidden="true" /> Copy link
                </button>
              </div>
            )}
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Name</th>
                    <th>Customer</th>
                    <th>Platform</th>
                    <th>Email</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.recipients.map((r) => (
                    <tr key={r.contactId}>
                      <td>{r.name}</td>
                      <td>{r.accountName}</td>
                      <td>{r.platform || '—'}</td>
                      <td>{r.email}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {preview && preview.excluded.length > 0 && (
        <div className="card">
          <div className="card-body">
            <h2>{preview.excluded.length} left out</h2>
            <div className="table-wrap">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Name</th>
                    <th>Customer</th>
                    <th>Why</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.excluded.map((x) => (
                    <tr key={x.contactId}>
                      <td>{x.name}</td>
                      <td>{x.accountName}</td>
                      <td>{x.reason}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
