import React from 'react';
import type { DocTabProps } from './shared';
import { Combobox } from '../../components/Combobox';

/** Atlas platform settings, in three columns. */
export const AtlasTab: React.FC<DocTabProps> = ({ draft, canEdit, patch }) => (
  <div className="card">
    <div className="card-header">
      <h3>Atlas Platform Settings</h3>
    </div>
    <div className="card-body">
      <div className="settings-3col">
        <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
          <div className="form-group">
            <label htmlFor="doc-portal-authentication-method-2">Portal Authentication Method</label>
            <Combobox id="doc-portal-authentication-method-2"
              className="select"
              disabled={!canEdit}
              value={draft.atlasSettings.portalAuthMethod}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    portalAuthMethod: e.target.value as 'SSO' | 'User Accounts',
                  },
                })
              }
            >
              <option value="SSO">SSO</option>
              <option value="User Accounts">User Accounts</option>
            </Combobox>
          </div>
          <div className="form-group">
            <label htmlFor="doc-external-access">External Access</label>
            <input id="doc-external-access"
              className="input"
              disabled={!canEdit}
              value={draft.atlasSettings.externalAccess}
              onChange={(e) =>
                patch({
                  atlasSettings: { ...draft.atlasSettings, externalAccess: e.target.value },
                })
              }
            />
          </div>
          <div className="form-group">
            <label htmlFor="doc-allowlist-file-extensions">Allowlist File Extensions</label>
            <input id="doc-allowlist-file-extensions"
              className="input"
              disabled={!canEdit}
              value={draft.atlasSettings.allowlistFileExtensions}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    allowlistFileExtensions: e.target.value,
                  },
                })
              }
            />
          </div>
        </div>

        <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
          <div className="form-group">
            <label htmlFor="doc-device-quarantine-days-2">Device Quarantine Days</label>
            <input id="doc-device-quarantine-days-2"
              className="input"
              type="number"
              disabled={!canEdit}
              value={draft.atlasSettings.deviceQuarantineDays}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    deviceQuarantineDays: Number(e.target.value),
                  },
                })
              }
            />
          </div>
          <div className="form-group">
            <label htmlFor="doc-quarantine-delete-action-2">Quarantine Delete Action</label>
            <Combobox id="doc-quarantine-delete-action-2"
              className="select"
              disabled={!canEdit}
              value={draft.atlasSettings.deviceQuarantineDeleteAction}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    deviceQuarantineDeleteAction: e.target.value as
                      | 'Delete'
                      | 'Inactive'
                      | 'Archive',
                  },
                })
              }
            >
              <option value="Delete">Delete</option>
              <option value="Inactive">Inactive</option>
              <option value="Archive">Archive</option>
            </Combobox>
          </div>
          <label className="toggle-item">
            <span>Enable Atlassian Integration</span>
            <input
              type="checkbox"
              disabled={!canEdit}
              checked={draft.atlasSettings.enableAtlassianIntegration}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    enableAtlassianIntegration: e.target.checked,
                  },
                })
              }
            />
          </label>
        </div>

        <div className="form-grid" style={{ gridTemplateColumns: '1fr' }}>
          <div className="form-group">
            <label htmlFor="doc-historic-software-usage-metering-months">Historic Software Usage Metering (Months)</label>
            <input id="doc-historic-software-usage-metering-months"
              className="input"
              type="number"
              disabled={!canEdit}
              value={draft.atlasSettings.historicSoftwareUsageMeteringMonths}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    historicSoftwareUsageMeteringMonths: Number(e.target.value),
                  },
                })
              }
            />
          </div>
          <div className="form-group">
            <label htmlFor="doc-user-quarantine-days-2">User Quarantine Days</label>
            <input id="doc-user-quarantine-days-2"
              className="input"
              type="number"
              disabled={!canEdit}
              value={draft.atlasSettings.userQuarantineDays}
              onChange={(e) =>
                patch({
                  atlasSettings: {
                    ...draft.atlasSettings,
                    userQuarantineDays: Number(e.target.value),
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
