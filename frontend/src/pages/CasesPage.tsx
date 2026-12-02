import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Search, Ticket } from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const CasesPage: React.FC = () => {
  const { cases } = useSamSyncData();
  const [search, setSearch] = useState('');
  const [activeOnly, setActiveOnly] = useState(false);

  const hasFilters = search.trim() !== '' || activeOnly;

  const filtered = cases.filter((c) => {
    const matchesActive = !activeOnly || c.isActive;
    const matchesText =
      c.caseNumber.toLowerCase().includes(search.toLowerCase()) ||
      c.accountName.toLowerCase().includes(search.toLowerCase()) ||
      c.shortDescription.toLowerCase().includes(search.toLowerCase());
    return matchesActive && matchesText;
  });

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Support Cases</h1>
          <p className="page-desc">
            Select any case to inspect details, priority, and assigned support ownership.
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
                  aria-label="Search cases by number, customer, or description"
                  placeholder="Search case #, customer, or summary..."
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>
              <label htmlFor="active-cases-only" style={{ display: 'flex', alignItems: 'center', gap: 8, fontWeight: 600 }}>
                <input
                  id="active-cases-only"
                  type="checkbox"
                  checked={activeOnly}
                  onChange={(e) => setActiveOnly(e.target.checked)}
                />
                Show Active Cases Only
              </label>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setActiveOnly(false);
                  }}
                >
                  Clear filters
                </button>
              )}
            </div>
            <span style={{ fontSize: 12.5, color: 'var(--muted)' }}>
              Showing {filtered.length} of {cases.length} case(s)
            </span>
          </div>

          {filtered.length === 0 ? (
            <div className="empty-state">
              <Ticket size={28} style={{ opacity: 0.45 }} aria-hidden="true" />
              <p>No support cases match your current filter.</p>
              {hasFilters && (
                <button
                  type="button"
                  className="btn"
                  onClick={() => {
                    setSearch('');
                    setActiveOnly(false);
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
                    <th>Case Number</th>
                    <th>Customer</th>
                    <th>Contact</th>
                    <th>Short Description</th>
                    <th>Assigned User</th>
                    <th>State</th>
                    <th>Priority</th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {filtered.map((c) => (
                    <tr key={c.id}>
                      <td>
                        <Link to={`/cases/${c.id}`} className="table-link">
                          {c.caseNumber}
                        </Link>
                      </td>
                      <td>{c.accountName}</td>
                      <td>{c.contactName}</td>
                      <td>{c.shortDescription}</td>
                      <td>{c.assignedUser}</td>
                      <td>{c.state}</td>
                      <td>
                        <span className={`badge ${c.priority === 'P1' ? 'badge-red' : 'badge-amber'}`}>
                          {c.priority}
                        </span>
                      </td>
                      <td>
                        <span className={`badge ${c.isActive ? 'badge-green' : 'badge-gray'}`}>
                          {c.isActive ? 'Active' : 'Closed'}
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
