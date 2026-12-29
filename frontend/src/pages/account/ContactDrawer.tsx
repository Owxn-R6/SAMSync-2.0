import React from 'react';
import { Save, Trash2, X } from 'lucide-react';
import { useSamSyncData } from '../../context/SamSyncDataContext';
import { INFLUENCE_LEVELS, STAKEHOLDER_ROLES } from '../../data/stakeholders';
import { reportsToChoices } from '../../data/accountHierarchy';
import { AccountContact } from '../../types';
import { Combobox } from '../../components/Combobox';
import { MailingOptOut } from './MailingOptOut';
import { ContactPersonalData } from './PersonalData';
import { formatDate } from '../../utils/localDate';

interface Props {
  contact: AccountContact;
  onChange: (contact: AccountContact) => void;
  canWrite: boolean;
  onSubmit: (e: React.FormEvent) => void;
  /** Issue #180: removes a saved contact from the account. */
  onRemove?: () => void;
  onClose: () => void;
}

/** Slide-over drawer to add or edit one of the account's contacts. */
export function ContactDrawer({ contact: editingContact, onChange: setEditingContact, canWrite, onSubmit, onRemove, onClose }: Props) {
  const { contacts } = useSamSyncData();
  const saved = contacts.some((c) => c.id === editingContact.id);
  return (
    <div className="overlay" data-dismiss onClick={onClose}>
      <div className="drawer" onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <h3>{saved ? 'Edit Contact' : 'New Contact'}</h3>
          <button className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={onSubmit} style={{ display: 'flex', flexDirection: 'column', flex: 1 }}>
          <div className="drawer-body">
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="acc-full-name">Full Name *</label>
                <input id="acc-full-name"
                  className="input"
                  required
                  disabled={!canWrite}
                  value={editingContact.fullName}
                  onChange={(e) =>
                    setEditingContact({ ...editingContact, fullName: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="acc-email">Email</label>
                <input id="acc-email"
                  className="input"
                  disabled={!canWrite}
                  value={editingContact.email}
                  onChange={(e) =>
                    setEditingContact({ ...editingContact, email: e.target.value })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="acc-application-username">Application Username</label>
                <input id="acc-application-username"
                  className="input"
                  disabled={!canWrite}
                  value={editingContact.applicationUsername}
                  onChange={(e) =>
                    setEditingContact({
                      ...editingContact,
                      applicationUsername: e.target.value,
                    })
                  }
                />
              </div>
              <div className="form-group">
                <label htmlFor="acc-account-permission">Customer Permission</label>
                <Combobox id="acc-account-permission"
                  className="select"
                  disabled={!canWrite}
                  value={editingContact.accountPermission}
                  onChange={(e) =>
                    setEditingContact({
                      ...editingContact,
                      accountPermission: e.target.value as AccountContact['accountPermission'],
                    })
                  }
                >
                  <option value="Viewer">Viewer</option>
                  <option value="Viewer with reports">Viewer with reports</option>
                  <option value="User">User</option>
                  <option value="Administrator">Administrator</option>
                  <option value="System Administrator">System Administrator</option>
                  <option value="Licensing Administrator">Licensing Administrator</option>
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="acc-stakeholder-role">Stakeholder Role</label>
                <Combobox id="acc-stakeholder-role"
                  className="select"
                  disabled={!canWrite}
                  value={editingContact.stakeholderRole ?? ''}
                  onChange={(e) => setEditingContact({ ...editingContact, stakeholderRole: e.target.value })}
                >
                  <option value="">Not set</option>
                  {STAKEHOLDER_ROLES.map((o) => <option key={o} value={o}>{o}</option>)}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="acc-influence">Influence</label>
                <Combobox id="acc-influence"
                  className="select"
                  disabled={!canWrite}
                  value={editingContact.influence ?? ''}
                  onChange={(e) => setEditingContact({ ...editingContact, influence: e.target.value })}
                >
                  <option value="">Not set</option>
                  {INFLUENCE_LEVELS.map((o) => <option key={o} value={o}>{o}</option>)}
                </Combobox>
              </div>
              <div className="form-group">
                <label htmlFor="acc-reports-to">Reports To</label>
                <Combobox id="acc-reports-to"
                  className="select"
                  disabled={!canWrite}
                  value={editingContact.reportsToContactId ?? ''}
                  onChange={(e) => setEditingContact({ ...editingContact, reportsToContactId: e.target.value })}
                >
                  <option value="">Nobody</option>
                  {reportsToChoices(contacts, editingContact).map((c) => <option key={c.id} value={c.id}>{c.fullName}</option>)}
                </Combobox>
              </div>
              <div className="form-group">
                <label style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <input
                    type="checkbox"
                    disabled={!canWrite}
                    checked={editingContact.isLeadContact}
                    onChange={(e) =>
                      setEditingContact({ ...editingContact, isLeadContact: e.target.checked })
                    }
                  />
                  Lead contact (Main when ServiceNow has no primary contact)
                </label>
              </div>
              {saved && (
                <div className="form-group">
                  <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
                    Last spoke to: {editingContact.lastSpokeTo ? formatDate(editingContact.lastSpokeTo) : 'no activity logged with them yet'}
                  </span>
                </div>
              )}
            </div>
            {saved && <MailingOptOut contactId={editingContact.id} canWrite={canWrite} />}
            {saved && <ContactPersonalData contactId={editingContact.id} />}
          </div>
          <div className="modal-footer">
            {canWrite && saved && onRemove && (
              <button type="button" className="btn" style={{ marginRight: 'auto' }} onClick={onRemove}>
                <Trash2 size={14} /> Remove from customer
              </button>
            )}
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            {canWrite && (
              <button type="submit" className="btn btn-primary">
                <Save size={14} /> Save Contact
              </button>
            )}
          </div>
        </form>
      </div>
    </div>
  );
}
