import { CommentThread } from '../../components/CommentThread';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { MANAGED_SERVICE_TYPES, selectOptions } from '../../data/accountFieldOptions';
import { Account } from '../../types';
import { Combobox } from '../../components/Combobox';
import { PersonPicker } from '../../components/PersonPicker';

interface Props {
  accountId: string;
  draft: Account;
  patch: (fields: Partial<Account>) => void;
  canWrite: boolean;
}

/** Intelligence and managed service alignment, beside the account's notes. */
export function AccountIntelligenceTab({ accountId, draft, patch, canWrite }: Props) {
  const { notes, addNote, deleteNote, users } = useSamSyncData();
  const myNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === accountId);
  return (
    <div className="split-2col">
      <div className="card">
        <div className="card-header">
          <h3>Intelligence &amp; Managed Service Alignment</h3>
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group">
              <label htmlFor="acc-analyst">Analyst Aligned</label>
              <PersonPicker
                id="acc-analyst"
                disabled={!canWrite}
                users={users}
                emptyLabel="Not assigned"
                userId={draft.intelligenceAnalystUserId}
                name={draft.intelligenceAnalyst}
                onChange={(id, name) => patch({ intelligenceAnalystUserId: id, intelligenceAnalyst: name })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-sam-support">SAM Support</label>
              <PersonPicker
                id="acc-sam-support"
                disabled={!canWrite}
                users={users}
                emptyLabel="Not assigned"
                userId={draft.samSupportOwnerUserId}
                name={draft.samSupportOwner}
                onChange={(id, name) => patch({ samSupportOwnerUserId: id, samSupportOwner: name })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-l3">L3 Escalation</label>
              <PersonPicker
                id="acc-l3"
                disabled={!canWrite}
                users={users}
                emptyLabel="Not assigned"
                userId={draft.l3EscalationUserId}
                name={draft.l3Escalation}
                onChange={(id, name) => patch({ l3EscalationUserId: id, l3Escalation: name })}
              />
            </div>
            <div className="form-group">
              <label htmlFor="acc-managed-service-type">Managed Service Type</label>
              <Combobox
                id="acc-managed-service-type"
                className="select"
                disabled={!canWrite}
                value={draft.managedServiceType ?? ''}
                onChange={(e) => patch({ managedServiceType: e.target.value || undefined })}
              >
                <option value="">Select a type</option>
                {selectOptions(MANAGED_SERVICE_TYPES, draft.managedServiceType).map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group full">
              <label htmlFor="acc-vendors">Vendors</label>
              <textarea id="acc-vendors"
                className="textarea"
                rows={3}
                disabled={!canWrite}
                value={draft.vendors}
                onChange={(e) => patch({ vendors: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="checkbox"
                  disabled={!canWrite}
                  checked={draft.includeAmsInReports}
                  onChange={(e) => patch({ includeAmsInReports: e.target.checked })}
                />
                AMs in Reports
              </label>
            </div>
            <div className="form-group">
              <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="checkbox"
                  disabled={!canWrite}
                  checked={draft.enableTier2Uploads}
                  onChange={(e) => patch({ enableTier2Uploads: e.target.checked })}
                />
                Tier 2 Uploads
              </label>
            </div>
            <div className="form-group">
              <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="checkbox"
                  disabled={!canWrite}
                  checked={draft.archiveMachines}
                  onChange={(e) => patch({ archiveMachines: e.target.checked })}
                />
                Archive Machines
              </label>
            </div>
            <div className="form-group">
              <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                <input
                  type="checkbox"
                  disabled={!canWrite}
                  checked={draft.saasReporting}
                  onChange={(e) => patch({ saasReporting: e.target.checked })}
                />
                SaaS Reporting
              </label>
            </div>
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>Intelligence notes</h3>
        </div>
        <div className="card-body">
          <CommentThread
            entityType="Account"
            entityId={accountId}
            notes={myNotes}
            onAddNote={addNote}
            onDeleteNote={deleteNote}
            canWrite={canWrite}
          />
        </div>
      </div>
    </div>
  );
}
