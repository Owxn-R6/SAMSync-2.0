import { HelpTip } from '../../components/HelpTip';
import { useEffect, useState } from 'react';
import { CommentThread } from '../../components/CommentThread';
import { PersonPicker } from '../../components/PersonPicker';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { selectOptions } from '../../data/accountFieldOptions';
import { useOptionLists } from '../../data/optionLists';
import { Account } from '../../types';
import { Combobox } from '../../components/Combobox';
import { fetchWithFallback } from '../../api/client';
import { useRole } from '../../auth/RoleContext';

interface SlaPolicy {
  id: string;
  name: string;
}

interface Props {
  accountId: string;
  draft: Account;
  patch: (fields: Partial<Account>) => void;
  canWrite: boolean;
}

/** Intelligence and managed service alignment, beside the account's notes. */
export function AccountIntelligenceTab({ accountId, draft, patch, canWrite }: Props) {
  const { notes, addNote, deleteNote } = useSamSyncData();
  const lists = useOptionLists();
  const myNotes = notes.filter((n) => n.entityType === 'Account' && n.entityId === accountId);
  const { role } = useRole();
  const [policies, setPolicies] = useState<SlaPolicy[]>([]);
  useEffect(() => {
    let cancelled = false;
    void fetchWithFallback<SlaPolicy[]>('/accounts/sla-policies', role, [])
      .then((res) => !cancelled && setPolicies(res.data))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [role]);
  const policyId = draft.slaPolicyId ?? '';
  return (
    <div className="split-2col">
      <div className="card">
        <div className="card-header">
          <h3>Intelligence &amp; Managed Service Alignment</h3>
        </div>
        <div className="card-body">
          <div className="form-grid">
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-analyst">Analyst Aligned</label><HelpTip field="analyst" /></div>
              <PersonPicker kind="intelAnalyst" id="acc-analyst"
                disabled={!canWrite}
                userId={draft.intelligenceAnalystUserId}
                name={draft.intelligenceAnalyst}
                onChange={(intelligenceAnalystUserId, intelligenceAnalyst) => patch({ intelligenceAnalystUserId, intelligenceAnalyst })}
              />
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-sam-support">SAM Support</label><HelpTip field="samSupport" /></div>
              <PersonPicker kind="samSupport" id="acc-sam-support"
                disabled={!canWrite}
                userId={draft.samSupportOwnerUserId}
                name={draft.samSupportOwner}
                onChange={(samSupportOwnerUserId, samSupportOwner) => patch({ samSupportOwnerUserId, samSupportOwner })}
              />
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-l3">L3 Escalation</label><HelpTip field="l3" /></div>
              <PersonPicker kind="l3" id="acc-l3"
                disabled={!canWrite}
                userId={draft.l3EscalationUserId}
                name={draft.l3Escalation}
                onChange={(l3EscalationUserId, l3Escalation) => patch({ l3EscalationUserId, l3Escalation })}
              />
            </div>
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-managed-service-type">Managed Service Type</label><HelpTip field="managedServiceType" /></div>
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
            <div className="form-group">
              <div className="label-row"><label htmlFor="acc-sla-policy">SLA Policy</label><HelpTip field="slaPolicy" /></div>
              <Combobox
                id="acc-sla-policy"
                className="select"
                disabled={!canWrite || (!draft.isManagedService && !policyId)}
                value={policyId}
                onChange={(e) => patch({ slaPolicyId: e.target.value })}
              >
                <option value="">Standard escalation limits</option>
                {policies.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name}
                  </option>
                ))}
                {policyId && !policies.some((p) => p.id === policyId) && <option value={policyId}>Removed policy (standard limits apply)</option>}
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
