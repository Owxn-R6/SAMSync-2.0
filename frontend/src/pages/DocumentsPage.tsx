import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { FileText, Search } from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const DocumentsPage: React.FC = () => {
  const { documents } = useSamSyncData();
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<'All' | 'Draft' | 'Final'>('All');

  const hasFilters = search.trim() !== '' || statusFilter !== 'All';

  const filtered = documents.filter((doc) => {
    const matchesText =
      doc.documentName.toLowerCase().includes(search.toLowerCase()) ||
      doc.accountName.toLowerCase().includes(search.toLowerCase()) ||
      doc.consultant.toLowerCase().includes(search.toLowerCase());
    const matchesStatus = statusFilter === 'All' || doc.status === statusFilter;
    return matchesText && matchesStatus;
  });

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>All Documents</h1>
          <p className="page-desc">
            Select a Healthcheck or Buildsheet to open its workspace and configure active modules.
          </p>
        </div>
      </div>

      <div className="card">
        <div className="card-body">
          <div className="toolbar">
            <div className="toolbar-left">
              <div className="search-box">
                <Search size={15} aria-hidden="true" />
                <input
                  className="input"
                  aria-label="Search documents by title, customer, or consultant"
                  placeholder="Search document, customer, or consultant..."
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <select
                className="select"
                aria-label="Filter documents by status"
                value={statusFilter}
                onChange={(e) => setStatusFilter(e.target.value as 'All' | 'Draft' | 'Final')}
              >
                <option value="All">Status: All</option>
                <option value="Draft">Draft</option>
                <option value="Final">Final</option>
              </select>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setStatusFilter('All');
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {filtered.length} of {documents.length} documents
            </span>
          </div>

          {filtered.length === 0 ? (
            <div className="empty-state">
              <FileText size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>No documents match your current filter.</p>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setStatusFilter('All');
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
          ) : (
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
                  {filtered.map((doc) => (
                    <tr key={doc.id}>
                      <td>
                        <Link to={`/documents/${doc.id}`} className="table-link">
                          {doc.documentName}
                        </Link>
                      </td>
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
          )}
        </div>
      </div>
    </div>
  );
};
