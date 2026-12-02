import React from 'react';
import { useNavigate } from 'react-router-dom';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const DocumentsPage: React.FC = () => {
  const { documents } = useSamSyncData();
  const navigate = useNavigate();

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>All Documents</h2>
          <p className="page-desc">
            Click any Healthcheck or Buildsheet to open its full-page workspace with dynamic module-driven tabs.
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
                  <th>Document Date</th>
                  <th>Customer</th>
                  <th>Project</th>
                  <th>Consultant</th>
                  <th>Format</th>
                  <th>Status</th>
                </tr>
              </thead>
              <tbody>
                {documents.map((doc) => (
                  <tr
                    key={doc.id}
                    className="clickable"
                    onClick={() => navigate(`/documents/${doc.id}`)}
                  >
                    <td style={{ fontWeight: 600, color: 'var(--accent)' }}>{doc.documentName}</td>
                    <td>{doc.documentDate}</td>
                    <td>{doc.accountName}</td>
                    <td>{doc.projectName}</td>
                    <td>{doc.consultant}</td>
                    <td>{doc.format}</td>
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
    </div>
  );
};
