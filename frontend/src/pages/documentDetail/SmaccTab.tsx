import React from 'react';
import type { DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

/** SMACC settings, in three columns. */
export const SmaccTab: React.FC<DocTabProps> = ({ draft, canEdit, patch }) => (
  <div className="card">
    <div className="card-header">
      <h3>SMACC Settings</h3>
    </div>
    <div className="card-body">
      <div className="settings-3col">
        <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
          <div className="form-group">
            <label htmlFor="doc-slm-portal-url">SLM Portal URL</label>
            <input id="doc-slm-portal-url"
              className="input"
              disabled={!canEdit}
              value={draft.smaccSettings.portalUrl}
              onChange={(e) =>
                patch({
                  smaccSettings: { ...draft.smaccSettings, portalUrl: e.target.value },
                })
              }
            />
          </div>
          <div className="form-group">
            <label htmlFor="doc-portal-authentication-method">Portal Authentication Method</label>
            <Combobox id="doc-portal-authentication-method"
              className="select"
              disabled={!canEdit}
              value={draft.smaccSettings.portalAuthMethod}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    portalAuthMethod: e.target.value as 'SSO' | 'User Accounts',
                  },
                })
              }
            >
              <option value="SSO">SSO</option>
              <option value="User Accounts">User Accounts</option>
            </Combobox>
          </div>
          <label className="toggle-item">
            <span>AD Device Discovery</span>
            <input
              type="checkbox"
              disabled={!canEdit}
              checked={draft.smaccSettings.adDeviceDiscovery}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    adDeviceDiscovery: e.target.checked,
                  },
                })
              }
            />
          </label>
          <label className="toggle-item">
            <span>Cloud App Metering</span>
            <input
              type="checkbox"
              disabled={!canEdit}
              checked={draft.smaccSettings.cloudAppMetering}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    cloudAppMetering: e.target.checked,
                  },
                })
              }
            />
          </label>
        </div>

        <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
          <label className="toggle-item">
            <span>Device Quarantine Active</span>
            <input
              type="checkbox"
              disabled={!canEdit}
              checked={draft.smaccSettings.deviceQuarantineActive}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    deviceQuarantineActive: e.target.checked,
                  },
                })
              }
            />
          </label>
          <div className="form-group">
            <label htmlFor="doc-device-quarantine-days">Device Quarantine Days</label>
            <input id="doc-device-quarantine-days"
              className="input"
              type="number"
              disabled={!canEdit}
              value={draft.smaccSettings.deviceQuarantineDays}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    deviceQuarantineDays: Number(e.target.value),
                  },
                })
              }
            />
          </div>
          <div className="form-group">
            <label htmlFor="doc-quarantine-delete-action">Quarantine Delete Action</label>
            <Combobox id="doc-quarantine-delete-action"
              className="select"
              disabled={!canEdit}
              value={draft.smaccSettings.quarantineAction}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    quarantineAction: e.target.value as 'Delete' | 'Inactive' | 'Archive',
                  },
                })
              }
            >
              <option value="Delete">Delete</option>
              <option value="Inactive">Inactive</option>
              <option value="Archive">Archive</option>
            </Combobox>
          </div>
        </div>

        <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
          <label className="toggle-item">
            <span>User Quarantine Active</span>
            <input
              type="checkbox"
              disabled={!canEdit}
              checked={draft.smaccSettings.userQuarantineActive}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    userQuarantineActive: e.target.checked,
                  },
                })
              }
            />
          </label>
          <div className="form-group">
            <label htmlFor="doc-user-quarantine-days">User Quarantine Days</label>
            <input id="doc-user-quarantine-days"
              className="input"
              type="number"
              disabled={!canEdit}
              value={draft.smaccSettings.userQuarantineDays}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    userQuarantineDays: Number(e.target.value),
                  },
                })
              }
            />
          </div>
          <div className="form-group">
            <label htmlFor="doc-compliance-cleanup-months">Compliance Cleanup Months</label>
            <input id="doc-compliance-cleanup-months"
              className="input"
              type="number"
              disabled={!canEdit}
              value={draft.smaccSettings.complianceCleanupMonths}
              onChange={(e) =>
                patch({
                  smaccSettings: {
                    ...draft.smaccSettings,
                    complianceCleanupMonths: Number(e.target.value),
                  },
                })
              }
            />
          </div>
        </div>
      </div>
    </div>
  </div>
);
