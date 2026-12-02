import React, { useEffect, useState } from 'react';
import { FileText, X } from 'lucide-react';
import { fetchWithFallback } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { mockDocuments } from '../data/mockData';
import { DocumentSections, SamDocument } from '../types';

const SECTION_LABELS: { key: keyof DocumentSections; label: string }[] = [
  { key: 'includeSignOff', label: 'Sign-Off Summary' },
  { key: 'includePlatformOverview', label: 'Platform Overview' },
  { key: 'includeServerSpecs', label: 'Hosted Server Specs' },
  { key: 'includeAgents', label: 'Deployed & Latest Agents' },
  { key: 'includeConnectors', label: 'SIM Connectors' },
  { key: 'includeAdDiscovery', label: 'AD Device Discovery' },
  { key: 'includeQuarantine', label: 'Quarantine Management' },
  { key: 'includeCompliance', label: 'Compliance & Licensing' },
  { key: 'includeCustomFields', label: 'Custom Fields Usage' },
  { key: 'includeCloudMetering', label: 'Cloud App Metering' },
  { key: 'includeRecommendations', label: 'HC Recommendations' },
  { key: 'includeOracleSettings', label: 'Oracle Settings' },
];

export const DocumentsPage: React.FC = () => {
  const { role, can } = useRole();
  const [docs, setDocs] = useState<SamDocument[]>(mockDocuments);
  const [selected, setSelected] = useState<SamDocument | null>(null);

  useEffect(() => {
    fetchWithFallback<SamDocument[]>('/documents', role, mockDocuments).then((r) =>
      setDocs(r.data)
    );
  }, [role]);

  const toggleSection = (key: keyof DocumentSections) => {
    if (!selected || !can('documents:write')) return;
    const updated: SamDocument = {
      ...selected,
      sections: {
        ...selected.sections,
        [key]: !selected.sections[key],
      },
    };
    setSelected(updated);
    setDocs((prev) => prev.map((d) => (d.id === updated.id ? updated : d)));
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>Documents (Healthchecks &amp; Buildsheets)</h2>
          <p className="page-desc">
            Normalizes 136-column <code>oh_Documents</code> and replaces <code>oh_DocumentTabToggle</code> JS with interactive 12-section toggles. (PDF generation worker intentionally deferred.)
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Document Name</th>
                  <th>Customer</th>
                  <th>Format</th>
                  <th>Consultant</th>
                  <th>Total Days (In + Out)</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {docs.map((doc) => (
                  <tr key={doc.id} className="clickable" onClick={() => setSelected(doc)}>
                    <td style={{ fontWeight: 600, color: 'var(--navy)' }}>{doc.documentName}</td>
                    <td>{doc.accountName}</td>
                    <td>{doc.format}</td>
                    <td>{doc.consultant}</td>
                    <td>{doc.totalConsultancyDays}d</td>
                    <td>
                      <span
                        className={`badge ${doc.status === 'Final' ? 'badge-green' : 'badge-amber'}`}
                      >
                        {doc.status}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      {selected && (
        <div className="overlay" onClick={() => setSelected(null)}>
          <div className="drawer" onClick={(e) => e.stopPropagation()}>
            <div className="drawer-header">
              <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                <FileText size={18} />
                <h3>{selected.documentName}</h3>
              </div>
              <button className="btn-icon" onClick={() => setSelected(null)}>
                <X size={18} />
              </button>
            </div>
            <div className="drawer-body">
              <div className="detail-grid" style={{ marginBottom: 16 }}>
                <div className="detail-field">
                  <div className="lbl">Customer &amp; Project</div>
                  <div className="val">
                    {selected.accountName} &bull; {selected.projectName}
                  </div>
                </div>
                <div className="detail-field">
                  <div className="lbl">Format &amp; Status</div>
                  <div className="val">
                    {selected.format} ({selected.status})
                  </div>
                </div>
                <div className="detail-field">
                  <div className="lbl">Portal URL &amp; Auth</div>
                  <div className="val">
                    {selected.portalUrl} ({selected.portalAuthMethod})
                  </div>
                </div>
                <div className="detail-field">
                  <div className="lbl">Total Consultancy Days</div>
                  <div className="val">
                    {selected.daysInBusinessHours} + {selected.daysOutOfHours} = {selected.totalConsultancyDays}
                  </div>
                </div>
              </div>

              <h3 style={{ margin: '0 0 10px', color: 'var(--navy)' }}>
                Included Document Sections (Replaces <code>oh_DocumentTabToggle</code>)
              </h3>
              <div className="toggle-grid">
                {SECTION_LABELS.map((item) => {
                  const enabled = selected.sections[item.key];
                  return (
                    <label key={item.key} className="toggle-item">
                      <span style={{ fontWeight: 600, fontSize: 13 }}>{item.label}</span>
                      <input
                        type="checkbox"
                        checked={enabled}
                        disabled={!can('documents:write')}
                        onChange={() => toggleSection(item.key)}
                      />
                    </label>
                  );
                })}
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
