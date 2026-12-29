import { HelpTip } from '../../components/HelpTip';
import { AccountManagerInput } from '../../components/AccountManagerInput';
import { ActivitiesCard } from '../../components/ActivitiesCard';
import { CaseDriversCard } from '../../components/CaseDrivers';
import { AccountContactsCard } from '../../components/AccountContactsCard';
import { SurveysCard } from '../../components/SurveysCard';
import { CommentThread } from '../../components/CommentThread';
import type { TableControls } from '../../components/useTableControls';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { locationAfterPlatformChange, locationsFor, PLATFORMS, selectOptions } from '../../data/accountFieldOptions';
import { Account, AccountContact } from '../../types';
import { Combobox } from '../../components/Combobox';
import { AccountGroupCard } from '../../components/AccountGroupCard';
import { ContactOrgTree } from '../../components/ContactOrgTree';
import { parentChoices } from '../../data/accountHierarchy';
import { formatDate, formatDateTime } from '../../utils/localDate';

interface Props {
  account: Account;
  draft: Account;
  patch: (fields: Partial<Account>) => void;
  canWrite: boolean;
  canBulkEdit: boolean;
  contactTable: TableControls<AccountContact>;
  activityVersion?: number;
  onHotChange: (mode: 'on' | 'off') => void;
  onAddContact: () => void;
  onEditContact: (contact: AccountContact) => void;
}

/** 3-column account summary: details, activities and notes, contacts. */
export function AccountSummaryTab({ account, draft, patch, canWrite, canBulkEdit, contactTable, activityVersion = 0, onHotChange, onAddContact, onEditContact }: Props) {
  const { notes, addNote, deleteNote, accounts, contacts } = useSamSyncData();
  const myNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === account.id);
  return (
    <div className="summary-3col">
      {/* Column 1: Customer Information, then its group (issue #556) */}
      <div>
      <div className="card">
        <div className="card-header">
          <h3>Customer Information</h3>
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group full">
              <label htmlFor="acc-account-name">Customer Name *</label>
              <input id="acc-account-name"
                className="input"
                disabled={!canWrite}
                value={draft.name}
                onChange={(e) => patch({ name: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-customer-type">Customer Type</label>
              <Combobox id="acc-customer-type"
                className="select"
                disabled={!canWrite}
                value={draft.customerType}
                onChange={(e) =>
                  patch({ customerType: e.target.value as Account['customerType'] })
                }
              >
                <option value="Platform">Platform</option>
                <option value="Intelligence">Intelligence</option>
                <option value="Consultancy only">Consultancy only</option>
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="acc-platform">Platform</label>
              <Combobox
                id="acc-platform"
                className="select"
                disabled={!canWrite}
                value={draft.platform}
                onChange={(e) =>
                  patch({
                    platform: e.target.value,
                    platformLocation: locationAfterPlatformChange(e.target.value, draft.platformLocation),
                  })
                }
              >
                <option value="">Select a platform</option>
                {selectOptions(PLATFORMS, draft.platform).map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="acc-platform-location">Platform Location</label>
              <Combobox
                id="acc-platform-location"
                className="select"
                disabled={!canWrite || locationsFor(draft.platform).length === 0}
                value={draft.platformLocation}
                onChange={(e) => patch({ platformLocation: e.target.value })}
              >
                <option value="">
                  {locationsFor(draft.platform).length === 0 ? 'Not applicable' : 'Select a location'}
                </option>
                {selectOptions(locationsFor(draft.platform), draft.platformLocation).map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group">
              <div className="label-row">
              <label htmlFor="acc-account-manager">
                Account Manager
                {account.accountManagerSetLocallyAt && (
                  <span style={{ fontSize: 12, color: 'var(--muted)', marginLeft: 6 }}
                    title={`Set ${formatDateTime(account.accountManagerSetLocallyAt)}. ServiceNow no longer changes it.`}>
                    (set by hand)
                  </span>
                )}
              </label>
              <HelpTip field="accountManager" />
              </div>
              <AccountManagerInput id="acc-account-manager"
                disabled={!canWrite}
                value={draft.accountManager}
                onChange={(accountManager) => patch({ accountManager })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-parent">Parent Customer</label>
              <Combobox id="acc-parent"
                className="select"
                disabled={!canWrite}
                value={draft.parentAccountId ?? ''}
                onChange={(e) => patch({ parentAccountId: e.target.value })}
              >
                <option value="">None</option>
                {parentChoices(accounts, account.id).map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name}
                  </option>
                ))}
              </Combobox>
            </div>
            {account.cjtContact && (
              <div className="form-group">
                <div className="label-row"><label htmlFor="acc-cjt-contact">CJT Contact</label><HelpTip field="cjtContact" /></div>
                <input id="acc-cjt-contact" className="input" disabled value={account.cjtContact} title="Set in ORBIT" />
              </div>
            )}
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-itxm">ITXM Specialist</label><HelpTip field="itxm" /></div>
              <AccountManagerInput id="acc-itxm"
                namesUrl="/accounts/itxm-specialists"
                disabled={!canWrite}
                value={draft.itxmSpecialist}
                onChange={(itxmSpecialist) => patch({ itxmSpecialist })}
              />
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-renewal-date">Renewal Date</label><HelpTip field="renewalDate" /></div>
              <input id="acc-renewal-date"
                className="input"
                type="date"
                disabled={!canWrite}
                value={draft.renewalDate ?? ''}
                onChange={(e) => patch({ renewalDate: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-device-count">
                Device Count
                {account.deviceCount != null && account.deviceCountSetAt && (
                  <span style={{ fontSize: 12, color: 'var(--muted)', marginLeft: 6 }}
                    title={account.deviceCountSource === 'SnowAtlas'
                      ? 'Active devices in the latest Snow Atlas reading. Type a number to set it by hand; Snow Atlas then leaves it alone.'
                      : 'Typed by hand. Snow Atlas no longer changes it.'}>
                    ({account.deviceCountSource === 'SnowAtlas' ? 'from Snow Atlas' : 'set by hand'}, {formatDate(account.deviceCountSetAt)})
                  </span>
                )}
              </label>
              <input id="acc-device-count"
                className="input"
                type="number"
                disabled={!canWrite}
                min={0}
                value={draft.deviceCount ?? ''}
                onChange={(e) => patch({ deviceCount: e.target.value === '' ? null : Math.max(0, Number(e.target.value)) })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-servicenow-id">ServiceNow ID</label>
              <input id="acc-servicenow-id"
                className="input"
                disabled={!canWrite}
                value={draft.serviceNowId ?? ''}
                onChange={(e) => patch({ serviceNowId: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="checkbox"
                  disabled={!canWrite}
                  checked={draft.isManagedService}
                  onChange={(e) => patch({ isManagedService: e.target.checked })}
                />
                Is Managed Service
              </label>
            </div>
            <div className="form-group">
              <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="checkbox"
                  disabled={!canWrite}
                  checked={draft.isHotCustomer}
                  onChange={(e) => {
                    // Going HOT asks why; coming off HOT asks how it was resolved. Undo a change not yet saved without asking.
                    if (e.target.checked === account.isHotCustomer) patch({ isHotCustomer: e.target.checked, hotReason: account.hotReason, hotResolution: undefined });
                    else onHotChange(e.target.checked ? 'on' : 'off');
                  }}
                />
                Is HOT Customer
              </label>
            </div>
          </div>
        </div>
      </div>

      <AccountGroupCard accountId={account.id} />
      </div>

      {/* Column 2: Activities, then Timeline & Attachments */}
      <div>
      <ActivitiesCard key={`${account.id}-${activityVersion}`} accountId={account.id} canWrite={canWrite} />
      <CaseDriversCard key={`drivers-${account.id}`} accountId={account.id} />
      <div className="card">
        <div className="card-header">
          <h3>Notes ({myNotes.length})</h3>
        </div>
        <div className="card-body">
          <CommentThread
            entityType="Account"
            entityId={account.id}
            notes={myNotes}
            onAddNote={addNote}
            onDeleteNote={deleteNote}
            canWrite={canWrite}
          />
        </div>
      </div>
      </div>

      {/* Column 3: Primary Contact + Contacts Subgrid */}
      <div>
        <AccountContactsCard
          key={account.id}
          table={contactTable}
          canWrite={canWrite}
          canBulkEdit={canBulkEdit}
          onAdd={onAddContact}
          onEdit={onEditContact}
        />
        <ContactOrgTree contacts={contacts.filter((c) => c.accountId === account.id)} onEdit={onEditContact} />
        <SurveysCard key={`surveys-${account.id}`} accountId={account.id} />
      </div>
    </div>
  );
}
