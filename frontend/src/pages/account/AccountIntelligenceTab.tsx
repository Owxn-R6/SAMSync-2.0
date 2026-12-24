import { CommentThread } from '../../components/CommentThread';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { selectOptions } from '../../data/accountFieldOptions';
import { useOptionLists } from '../../data/optionLists';
import { Account } from '../../types';
import { Combobox } from '../../components/Combobox';

interface Props {
  accountId: string;
  draft: Account;
  patch: (fields: Partial<Account>) => void;
  canWrite: boolean;
  analystNames: string[];
  /** Set when the user may edit the people lists. */
  onManageLists?: () => void;
}

/** Intelligence and managed service alignment, beside the account's notes. */
export function AccountIntelligenceTab({ accountId, draft, patch, canWrite, analystNames, onManageLists }: Props) {
  const { notes, addNote, deleteNote } = useSamSyncData();
  const lists = useOptionLists();
  const myNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === accountId);
  return (
    <div className="split-2col">
      <div className="card">
        <div className="card-header">
          <h3>Intelligence &amp; Managed Service Alignment</h3>
          {onManageLists && (
            <button type="button" className="btn btn-sm" onClick={onManageLists}>
              Manage people lists
            </button>
          )}
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group">
              <label htmlFor="acc-analyst">Analyst Aligned</label>
              <Combobox
                id="acc-analyst"
                className="select"
                disabled={!canWrite}
                value={draft.intelligenceAnalyst}
                onChange={(e) => patch({ intelligenceAnalyst: e.target.value })}
              >
                <option value="">Not assigned</option>
                {selectOptions(analystNames, draft.intelligenceAnalyst, 'not on the list').map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="acc-sam-support">SAM Support</label>
              <Combobox
                id="acc-sam-support"
                className="select"
                disabled={!canWrite}
                value={draft.samSupportOwner}
                onChange={(e) => patch({ samSupportOwner: e.target.value })}
              >
                <option value="">Not assigned</option>
                {selectOptions(analystNames, draft.samSupportOwner, 'not on the list').map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="form-group">
              <label htmlFor="acc-l3">L3 Escalation</label>
              <Combobox
                id="acc-l3"
                className="select"
                disabled={!canWrite}
                value={draft.l3Escalation}
                onChange={(e) => patch({ l3Escalation: e.target.value })}
              >
                <option value="">Not assigned</option>
                {selectOptions(analystNames, draft.l3Escalation, 'not on the list').map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </Combobox>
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
                {selectOptions(lists.ManagedServiceType, draft.managedServiceType).map((o) => (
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
