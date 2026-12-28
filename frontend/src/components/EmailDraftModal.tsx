import React, { useEffect, useMemo, useState } from 'react';
import { Copy, Send, X } from 'lucide-react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';

export type EmailTemplateCategory = 'Vulnerability' | 'Maintenance' | 'ServiceUpdate' | 'Incident';

export interface EmailTemplate {
  id: string;
  name: string;
  category: EmailTemplateCategory;
  subject: string;
  body: string;
}

export interface EmailDraftContext {
  customerName?: string;
  platform?: string;
  contactName?: string;
  date?: string;
}

export interface MailingRecipientOption {
  contactId: string;
  name: string;
  email: string;
  accountName: string;
}

interface AccountRecipientContact {
  contactId: string;
  fullName: string;
  email: string | null;
  hasValidEmail: boolean;
  isSuppressed: boolean;
  isLeadContact: boolean;
  applicationRole?: string | null;
}

interface StaffUserOption {
  id: string;
  fullName: string;
  email: string;
}

interface CustomerEmailStatus {
  canSend: boolean;
  smtpConfigured: boolean;
  isDemo: boolean;
  simulated?: boolean;
  reason?: string | null;
}

interface SendCustomerEmailResult {
  sentAccountCount: number;
  sentRecipientCount: number;
  simulated?: boolean;
  activityIds: string[];
  skipped: { contactId?: string | null; name: string; reason: string }[];
  failed: { accountId: string; accountName: string; reason: string }[];
}

const CATEGORIES: { value: '' | EmailTemplateCategory; label: string }[] = [
  { value: '', label: 'All categories' },
  { value: 'Vulnerability', label: 'Vulnerability' },
  { value: 'Maintenance', label: 'Maintenance' },
  { value: 'ServiceUpdate', label: 'Service update' },
  { value: 'Incident', label: 'Incident' },
];

const CATEGORY_LABEL: Record<string, string> = {
  Vulnerability: 'Vulnerability',
  Maintenance: 'Maintenance',
  ServiceUpdate: 'Service update',
  Incident: 'Incident',
};

const PLACEHOLDER_KEYS = ['customerName', 'platform', 'contactName', 'date'] as const;

function fillTemplateText(text: string, context: EmailDraftContext): string {
  let result = text;
  for (const key of PLACEHOLDER_KEYS) {
    const val = context[key]?.trim();
    if (val) {
      result = result.split(`{{${key}}}`).join(val);
    }
  }
  return result;
}

function findUnfilledPlaceholders(subject: string, body: string): string[] {
  const matches = `${subject}\n${body}`.match(/\{\{\w+\}\}/g) ?? [];
  return Array.from(new Set(matches));
}

interface EmailDraftModalProps {
  context?: EmailDraftContext;
  accountId?: string;
  mailingRecipients?: MailingRecipientOption[];
  onSent?: () => void;
  onClose: () => void;
}

/**
 * Browse shared email templates, auto-fill known customer fields, edit locally,
 * copy Subject/Body to clipboard, or send plain-text email directly and log it to account activities.
 */
export const EmailDraftModal: React.FC<EmailDraftModalProps> = ({
  context,
  accountId,
  mailingRecipients,
  onSent,
  onClose,
}) => {
  const { role } = useRole();
  const { showToast } = useToast();

  const ctx = useMemo<EmailDraftContext>(
    () => ({
      customerName: context?.customerName,
      platform: context?.platform,
      contactName: context?.contactName,
      date: context?.date,
    }),
    [context?.customerName, context?.platform, context?.contactName, context?.date]
  );

  const isMailingMode = Boolean(mailingRecipients);
  const hasRecipientPicker = Boolean(accountId || mailingRecipients);

  const [templates, setTemplates] = useState<EmailTemplate[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [categoryFilter, setCategoryFilter] = useState<'' | EmailTemplateCategory>('');
  const [selectedId, setSelectedId] = useState('');
  const [subject, setSubject] = useState('');
  const [body, setBody] = useState('');

  const [status, setStatus] = useState<CustomerEmailStatus | null>(null);
  const [statusLoading, setStatusLoading] = useState(true);

  const [accountContacts, setAccountContacts] = useState<AccountRecipientContact[]>([]);
  const [staffUsers, setStaffUsers] = useState<StaffUserOption[]>([]);
  const [recipientsLoading, setRecipientsLoading] = useState(Boolean(accountId && !mailingRecipients));
  const [recipientsError, setRecipientsError] = useState('');

  const [selectedToIds, setSelectedToIds] = useState<string[]>([]);
  const [selectedCcIds, setSelectedCcIds] = useState<string[]>([]);
  const [ccStaffEnabled, setCcStaffEnabled] = useState(false);
  const [selectedStaffUserId, setSelectedStaffUserId] = useState('');
  const [additionalEmailInput, setAdditionalEmailInput] = useState('');
  const [replyToSender, setReplyToSender] = useState(true);
  const [includeUnsubscribeLink, setIncludeUnsubscribeLink] = useState(false);

  const [mailingFilter, setMailingFilter] = useState('');
  const [selectedMailingIds, setSelectedMailingIds] = useState<string[]>(() =>
    mailingRecipients ? mailingRecipients.map((r) => r.contactId) : []
  );

  const [sending, setSending] = useState(false);
  const [sendError, setSendError] = useState('');
  const [failedAccounts, setFailedAccounts] = useState<SendCustomerEmailResult['failed']>([]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose]);

  useEffect(() => {
    let cancelled = false;
    apiJson<EmailTemplate[]>('/email-templates', role)
      .then((rows) => {
        if (cancelled) return;
        setTemplates(rows);
        if (rows.length > 0) {
          setSelectedId(rows[0].id);
          setSubject(fillTemplateText(rows[0].subject, ctx));
          setBody(fillTemplateText(rows[0].body, ctx));
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Unable to load email templates.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [role, ctx]);

  useEffect(() => {
    let cancelled = false;
    apiJson<CustomerEmailStatus>('/customer-emails/status', role)
      .then((res) => {
        if (!cancelled) setStatus(res);
      })
      .catch(() => {
        if (!cancelled) {
          setStatus({
            canSend: false,
            smtpConfigured: false,
            isDemo: false,
            reason: 'Could not check direct email status.',
          });
        }
      })
      .finally(() => {
        if (!cancelled) setStatusLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [role]);

  useEffect(() => {
    if (!accountId || mailingRecipients) return;
    let cancelled = false;
    apiJson<{ contacts: AccountRecipientContact[]; staffUsers: StaffUserOption[] }>(
      `/customer-emails/recipients?accountId=${encodeURIComponent(accountId)}`,
      role
    )
      .then((res) => {
        if (cancelled) return;
        setAccountContacts(res.contacts);
        setStaffUsers(res.staffUsers);
        setSelectedToIds(
          res.contacts
            .filter((c) => c.isLeadContact && c.hasValidEmail && !c.isSuppressed)
            .map((c) => c.contactId)
        );
        setSelectedCcIds([]);
        if (res.staffUsers.length > 0) {
          setSelectedStaffUserId(res.staffUsers[0].id);
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setRecipientsError(err instanceof Error ? err.message : 'Unable to load customer recipients.');
        }
      })
      .finally(() => {
        if (!cancelled) setRecipientsLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [accountId, mailingRecipients, role]);

  const filteredTemplates = useMemo(
    () => (categoryFilter ? templates.filter((t) => t.category === categoryFilter) : templates),
    [templates, categoryFilter]
  );

  const parsedAdditionalEmails = useMemo(
    () =>
      additionalEmailInput
        .split(/[;,]+/)
        .map((s) => s.trim())
        .filter(Boolean),
    [additionalEmailInput]
  );

  const filteredMailingRecipients = useMemo(() => {
    if (!mailingRecipients) return [];
    const q = mailingFilter.trim().toLowerCase();
    if (!q) return mailingRecipients;
    return mailingRecipients.filter(
      (r) =>
        r.name.toLowerCase().includes(q) ||
        r.accountName.toLowerCase().includes(q) ||
        r.email.toLowerCase().includes(q)
    );
  }, [mailingRecipients, mailingFilter]);

  const selectedMailingSet = useMemo(() => new Set(selectedMailingIds), [selectedMailingIds]);

  const distinctMailingAccounts = useMemo(
    () =>
      new Set(
        (mailingRecipients ?? [])
          .filter((r) => selectedMailingSet.has(r.contactId))
          .map((r) => r.accountName)
      ).size,
    [mailingRecipients, selectedMailingSet]
  );

  const isMultiAccountMailing = isMailingMode && distinctMailingAccounts > 1;
  const effectiveIncludeUnsubscribe = isMultiAccountMailing ? true : includeUnsubscribeLink;
  const totalSelectedToCount = isMailingMode
    ? selectedMailingIds.length
    : selectedToIds.length + parsedAdditionalEmails.length;

  const canClickSend =
    Boolean(status?.canSend) &&
    hasRecipientPicker &&
    totalSelectedToCount > 0 &&
    Boolean(subject.trim()) &&
    Boolean(body.trim()) &&
    !sending &&
    !loading &&
    !statusLoading;

  const sendDisabledHint = useMemo(() => {
    if (statusLoading) return '';
    if (!status?.canSend) return status?.reason || 'Direct email sending is unavailable.';
    if (!hasRecipientPicker) return 'Preview a mailing list or open Email draft from a customer to send directly.';
    if (totalSelectedToCount === 0) return 'Select at least one To recipient to send.';
    return '';
  }, [statusLoading, status, hasRecipientPicker, totalSelectedToCount]);

  const applyTemplate = (tpl: EmailTemplate) => {
    setSelectedId(tpl.id);
    setSubject(fillTemplateText(tpl.subject, ctx));
    setBody(fillTemplateText(tpl.body, ctx));
  };

  const handleCategoryChange = (nextCategory: '' | EmailTemplateCategory) => {
    setCategoryFilter(nextCategory);
    const matching = nextCategory ? templates.filter((t) => t.category === nextCategory) : templates;
    if (matching.length > 0 && !matching.some((t) => t.id === selectedId)) {
      applyTemplate(matching[0]);
    }
  };

  const handleTemplateChange = (id: string) => {
    const found = filteredTemplates.find((t) => t.id === id);
    if (found) applyTemplate(found);
  };

  const toggleToContact = (contactId: string) => {
    setSelectedToIds((prev) =>
      prev.includes(contactId) ? prev.filter((id) => id !== contactId) : [...prev, contactId]
    );
    setSelectedCcIds((prev) => prev.filter((id) => id !== contactId));
  };

  const toggleCcContact = (contactId: string) => {
    setSelectedCcIds((prev) =>
      prev.includes(contactId) ? prev.filter((id) => id !== contactId) : [...prev, contactId]
    );
    setSelectedToIds((prev) => prev.filter((id) => id !== contactId));
  };

  const selectAllContacts = () => {
    setSelectedToIds(
      accountContacts
        .filter((c) => c.hasValidEmail && !c.isSuppressed)
        .map((c) => c.contactId)
    );
    setSelectedCcIds([]);
  };

  const selectLeadContactsOnly = () => {
    setSelectedToIds(
      accountContacts
        .filter((c) => c.isLeadContact && c.hasValidEmail && !c.isSuppressed)
        .map((c) => c.contactId)
    );
    setSelectedCcIds([]);
  };

  const toggleMailingRecipient = (contactId: string) => {
    setSelectedMailingIds((prev) =>
      prev.includes(contactId) ? prev.filter((id) => id !== contactId) : [...prev, contactId]
    );
  };

  const copyText = async (value: string, label: string) => {
    try {
      await navigator.clipboard.writeText(value);
      showToast(`Copied ${label}`);
    } catch {
      showToast('Could not copy. Select the text and copy it by hand.', 'error');
    }
  };

  const isSimulatedDemo = Boolean(status?.canSend && (status.simulated || status.isDemo));

  const handleSend = async () => {
    if (!canClickSend) return;
    setSending(true);
    setSendError('');
    setFailedAccounts([]);
    try {
      const result = await apiJson<SendCustomerEmailResult>('/customer-emails/send', role, {
        method: 'POST',
        body: {
          accountId: accountId ?? null,
          toContactIds: isMailingMode ? selectedMailingIds : selectedToIds,
          ccContactIds: isMailingMode ? [] : selectedCcIds,
          ccUserIds: !isMailingMode && ccStaffEnabled && selectedStaffUserId ? [selectedStaffUserId] : [],
          additionalToEmails: !isMailingMode ? parsedAdditionalEmails : [],
          subject: subject.trim(),
          body: body.trim(),
          templateId: selectedId || null,
          replyToSender,
          includeUnsubscribeLink: effectiveIncludeUnsubscribe,
        },
      });

      if (result.sentAccountCount > 0) {
        onSent?.();
      }

      if (result.failed.length > 0) {
        setFailedAccounts(result.failed);
        showToast(
          result.sentAccountCount > 0
            ? `Sent to ${result.sentAccountCount} customer(s), ${result.failed.length} failed.`
            : 'Email delivery failed.',
          'error'
        );
        return;
      }

      const skipNote = result.skipped.length > 0 ? ` (${result.skipped.length} skipped)` : '';
      showToast(
        result.simulated || isSimulatedDemo
          ? `Simulated email to ${result.sentRecipientCount} recipient${result.sentRecipientCount === 1 ? '' : 's'} across ${result.sentAccountCount} customer${result.sentAccountCount === 1 ? '' : 's'}${skipNote} (demo mode — no real email sent).`
          : `Sent email to ${result.sentRecipientCount} recipient${result.sentRecipientCount === 1 ? '' : 's'} across ${result.sentAccountCount} customer${result.sentAccountCount === 1 ? '' : 's'}${skipNote}.`
      );
      onClose();
    } catch (err) {
      setSendError(err instanceof Error ? err.message : 'Unable to send email.');
    } finally {
      setSending(false);
    }
  };

  const unfilled = useMemo(() => findUnfilledPlaceholders(subject, body), [subject, body]);

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="email-draft-title"
        style={{ maxWidth: 740, width: '95%' }}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 id="email-draft-title">Email draft</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>

        <div className="modal-body" style={{ display: 'grid', gap: 12 }}>
          <div className="alert-info" role="note" style={{ marginBottom: 0 }}>
            {isSimulatedDemo
              ? 'Demo mode: emails are simulated (nothing is emailed). Sending runs the full workflow and logs an Email activity on the customer(s).'
              : status?.canSend
                ? 'Edit the text below for this send without changing the shared template. Sent emails are logged automatically as an Email activity.'
                : `${status?.reason ? `${status.reason} ` : ''}Edit the text below and copy it into your own mail client without changing the shared template.`}
          </div>

          {error && (
            <div className="alert-error" role="alert">
              {error}
            </div>
          )}

          {loading ? (
            <p className="page-desc">Loading templates...</p>
          ) : templates.length === 0 && !error ? (
            <p className="page-desc">No active email templates are available.</p>
          ) : (
            <>
              <div style={{ display: 'grid', gap: 10, gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))' }}>
                <div className="form-group">
                  <label htmlFor="draft-category">Category</label>
                  <select
                    id="draft-category"
                    className="input"
                    value={categoryFilter}
                    onChange={(e) => handleCategoryChange(e.target.value as '' | EmailTemplateCategory)}
                  >
                    {CATEGORIES.map((c) => (
                      <option key={c.value || 'all'} value={c.value}>
                        {c.label}
                      </option>
                    ))}
                  </select>
                </div>

                <div className="form-group">
                  <label htmlFor="draft-template">Template</label>
                  <select
                    id="draft-template"
                    className="input"
                    value={selectedId}
                    onChange={(e) => handleTemplateChange(e.target.value)}
                    disabled={filteredTemplates.length === 0}
                  >
                    {filteredTemplates.length === 0 ? (
                      <option value="">No templates in this category</option>
                    ) : (
                      filteredTemplates.map((t) => (
                        <option key={t.id} value={t.id}>
                          {t.name} ({CATEGORY_LABEL[t.category] ?? t.category})
                        </option>
                      ))
                    )}
                  </select>
                </div>
              </div>

              {unfilled.length > 0 && (
                <div className="badge badge-amber" role="status" style={{ justifySelf: 'start', whiteSpace: 'normal', textAlign: 'left' }}>
                  Unfilled placeholders: {unfilled.join(', ')}
                </div>
              )}

              <div className="form-group full">
                <label htmlFor="draft-subject">Subject</label>
                <input
                  id="draft-subject"
                  className="input"
                  value={subject}
                  onChange={(e) => setSubject(e.target.value)}
                />
              </div>

              <div className="form-group full">
                <label htmlFor="draft-body">Body</label>
                <textarea
                  id="draft-body"
                  className="input"
                  rows={8}
                  value={body}
                  onChange={(e) => setBody(e.target.value)}
                />
              </div>

              {accountId && !mailingRecipients && (
                <div style={{ display: 'grid', gap: 8, borderTop: '1px solid var(--border)', paddingTop: 10 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 8 }}>
                    <strong>Recipients</strong>
                    <div style={{ display: 'flex', gap: 6 }}>
                      <button type="button" className="btn btn-sm" onClick={selectAllContacts} disabled={recipientsLoading}>
                        Select all
                      </button>
                      <button type="button" className="btn btn-sm" onClick={selectLeadContactsOnly} disabled={recipientsLoading}>
                        Lead only
                      </button>
                    </div>
                  </div>

                  {recipientsError && (
                    <div className="alert-error" role="alert">
                      {recipientsError}
                    </div>
                  )}

                  {recipientsLoading ? (
                    <p className="page-desc">Loading recipients...</p>
                  ) : accountContacts.length === 0 ? (
                    <p className="page-desc">No active contacts on this customer.</p>
                  ) : (
                    <div style={{ maxHeight: 170, overflowY: 'auto', border: '1px solid var(--border)', borderRadius: 6, padding: 8, display: 'grid', gap: 6 }}>
                      {accountContacts.map((c) => {
                        const disabled = !c.hasValidEmail || c.isSuppressed;
                        return (
                          <div key={c.contactId} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
                            <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                                <input
                                  type="checkbox"
                                  aria-label={`To ${c.fullName}`}
                                  disabled={disabled}
                                  checked={selectedToIds.includes(c.contactId)}
                                  onChange={() => toggleToContact(c.contactId)}
                                />
                                To
                              </label>
                              <label style={{ display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                                <input
                                  type="checkbox"
                                  aria-label={`Cc ${c.fullName}`}
                                  disabled={disabled}
                                  checked={selectedCcIds.includes(c.contactId)}
                                  onChange={() => toggleCcContact(c.contactId)}
                                />
                                CC
                              </label>
                              <span>{c.fullName}</span>
                              {c.isLeadContact && <span className="badge badge-blue">Lead</span>}
                              {c.applicationRole && <span style={{ color: 'var(--muted)', fontSize: 12 }}>{c.applicationRole}</span>}
                              {c.email && <span style={{ color: 'var(--muted)', fontSize: 12 }}>{c.email}</span>}
                            </div>
                            {c.isSuppressed ? (
                              <span className="badge badge-amber">Opted out</span>
                            ) : !c.hasValidEmail ? (
                              <span className="badge badge-gray">No email</span>
                            ) : null}
                          </div>
                        );
                      })}
                    </div>
                  )}

                  {staffUsers.length > 0 && (
                    <div style={{ display: 'flex', alignItems: 'center', gap: 10, flexWrap: 'wrap' }}>
                      <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                        <input
                          type="checkbox"
                          checked={ccStaffEnabled}
                          onChange={(e) => setCcStaffEnabled(e.target.checked)}
                        />
                        CC Sync colleague
                      </label>
                      {ccStaffEnabled && (
                        <select
                          id="draft-staff-cc"
                          aria-label="Sync colleague"
                          className="input"
                          style={{ width: 'auto', minWidth: 220 }}
                          value={selectedStaffUserId}
                          onChange={(e) => setSelectedStaffUserId(e.target.value)}
                        >
                          {staffUsers.map((u) => (
                            <option key={u.id} value={u.id}>
                              {u.fullName} ({u.email})
                            </option>
                          ))}
                        </select>
                      )}
                    </div>
                  )}

                  <div className="form-group full">
                    <label htmlFor="draft-additional-email">Additional recipient email</label>
                    <input
                      id="draft-additional-email"
                      className="input"
                      placeholder="name@customer.com"
                      value={additionalEmailInput}
                      onChange={(e) => setAdditionalEmailInput(e.target.value)}
                    />
                  </div>
                </div>
              )}

              {mailingRecipients && (
                <div style={{ display: 'grid', gap: 8, borderTop: '1px solid var(--border)', paddingTop: 10 }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 8 }}>
                    <strong>
                      {selectedMailingIds.length} contact{selectedMailingIds.length === 1 ? '' : 's'} across{' '}
                      {distinctMailingAccounts} customer{distinctMailingAccounts === 1 ? '' : 's'} selected
                    </strong>
                    <div style={{ display: 'flex', gap: 6 }}>
                      <button
                        type="button"
                        className="btn btn-sm"
                        onClick={() => setSelectedMailingIds(mailingRecipients.map((r) => r.contactId))}
                      >
                        Select all
                      </button>
                      <button type="button" className="btn btn-sm" onClick={() => setSelectedMailingIds([])}>
                        Clear
                      </button>
                    </div>
                  </div>

                  <input
                    id="draft-mailing-filter"
                    aria-label="Filter recipients"
                    className="input"
                    placeholder="Filter by name, customer or email"
                    value={mailingFilter}
                    onChange={(e) => setMailingFilter(e.target.value)}
                  />

                  <div style={{ maxHeight: 170, overflowY: 'auto', border: '1px solid var(--border)', borderRadius: 6, padding: 8, display: 'grid', gap: 6 }}>
                    {filteredMailingRecipients.length === 0 ? (
                      <p className="page-desc">No recipients match this filter.</p>
                    ) : (
                      filteredMailingRecipients.map((r) => (
                        <label key={r.contactId} style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                          <input
                            type="checkbox"
                            aria-label={`Select ${r.name}`}
                            checked={selectedMailingSet.has(r.contactId)}
                            onChange={() => toggleMailingRecipient(r.contactId)}
                          />
                          <span>{r.name}</span>
                          <span style={{ color: 'var(--muted)', fontSize: 12 }}>({r.accountName})</span>
                          <span style={{ color: 'var(--muted)', fontSize: 12 }}>{r.email}</span>
                        </label>
                      ))
                    )}
                  </div>
                </div>
              )}

              {hasRecipientPicker && (
                <div style={{ display: 'flex', gap: 16, flexWrap: 'wrap', alignItems: 'center' }}>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={replyToSender}
                      onChange={(e) => setReplyToSender(e.target.checked)}
                    />
                    Reply-To my email
                  </label>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                    <input
                      type="checkbox"
                      checked={effectiveIncludeUnsubscribe}
                      disabled={isMultiAccountMailing}
                      onChange={(e) => setIncludeUnsubscribeLink(e.target.checked)}
                    />
                    Include unsubscribe link{isMultiAccountMailing ? ' (required for multi-customer sends)' : ''}
                  </label>
                </div>
              )}
            </>
          )}

          {sendError && (
            <div className="alert-error" role="alert">
              {sendError}
            </div>
          )}

          {failedAccounts.length > 0 && (
            <div className="alert-error" role="alert">
              <strong>Some emails could not be sent:</strong>
              <ul style={{ margin: '4px 0 0 18px', padding: 0 }}>
                {failedAccounts.map((f) => (
                  <li key={f.accountId}>
                    {f.accountName}: {f.reason}
                  </li>
                ))}
              </ul>
            </div>
          )}

          {sendDisabledHint && (
            <div style={{ color: 'var(--muted)', fontSize: 12.5 }} role="status">
              {sendDisabledHint}
            </div>
          )}
        </div>

        <div className="modal-footer" style={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <button type="button" className="btn" disabled={loading || !subject} onClick={() => void copyText(subject, 'subject')}>
              <Copy size={14} aria-hidden="true" /> Copy subject
            </button>
            <button type="button" className="btn" disabled={loading || !body} onClick={() => void copyText(body, 'body')}>
              <Copy size={14} aria-hidden="true" /> Copy body
            </button>
            <button
              type="button"
              className="btn"
              disabled={loading || (!subject && !body)}
              onClick={() => void copyText(`Subject: ${subject}\n\n${body}`, 'email draft')}
            >
              <Copy size={14} aria-hidden="true" /> Copy all
            </button>
          </div>
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
            <button
              type="button"
              className="btn btn-primary"
              disabled={!canClickSend}
              onClick={() => void handleSend()}
            >
              <Send size={14} aria-hidden="true" />{' '}
              {isSimulatedDemo
                ? (sending ? 'Simulating...' : 'Simulate send & log to customer(s)')
                : (sending ? 'Sending...' : 'Send & log to customer(s)')}
            </button>
            <button type="button" className="btn" onClick={onClose}>
              Close
            </button>
          </div>
        </div>
      </div>
    </div>
  );
};
