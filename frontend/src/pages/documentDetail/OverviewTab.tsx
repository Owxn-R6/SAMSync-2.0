import React from 'react';
import type { DocTabProps } from './shared';

/** Customer overview figures printed in the document. */
export const OverviewTab: React.FC<DocTabProps> = ({ draft, canEdit, patch }) => (
  <div className="card">
    <div className="card-header">
      <h3>Customer Overview Metrics</h3>
    </div>
    <div className="card-body">
      <div className="form-grid">
        <div className="form-group">
          <label htmlFor="doc-inventoried-devices">Inventoried Devices</label>
          <input id="doc-inventoried-devices"
            className="input"
            type="number"
            disabled={!canEdit}
            value={draft.overviewInventoriedDevices}
            onChange={(e) => patch({ overviewInventoriedDevices: Number(e.target.value) })}
          />
        </div>
        <div className="form-group">
          <label htmlFor="doc-licensed-devices">Licensed Devices</label>
          <input id="doc-licensed-devices"
            className="input"
            type="number"
            disabled={!canEdit}
            value={draft.overviewLicensedDevices}
            onChange={(e) => patch({ overviewLicensedDevices: Number(e.target.value) })}
          />
        </div>
        <div className="form-group">
          <label htmlFor="doc-renewal-date">Renewal Date</label>
          <input id="doc-renewal-date"
            className="input"
            type="date"
            disabled={!canEdit}
            value={draft.overviewRenewalDate}
            onChange={(e) => patch({ overviewRenewalDate: e.target.value })}
          />
        </div>
        <div className="form-group">
          <label htmlFor="doc-support-cases-last-12-months">Support Cases (Last 12 Months)</label>
          <input id="doc-support-cases-last-12-months"
            className="input"
            type="number"
            disabled={!canEdit}
            value={draft.overviewSupportCases12M}
            onChange={(e) => patch({ overviewSupportCases12M: Number(e.target.value) })}
          />
        </div>
      </div>
    </div>
  </div>
);
