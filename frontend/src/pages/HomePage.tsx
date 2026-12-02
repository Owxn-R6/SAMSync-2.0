import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Activity, Briefcase, Building2, FileText, RotateCcw, ShieldCheck, Ticket } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useSamSyncData } from '../context/SamSyncDataContext';

export const HomePage: React.FC = () => {
  const [tab, setTab] = useState<'welcome' | 'howto'>('welcome');
  const { role } = useRole();
  const { accounts, projects, documents, servers, cases, resetDemoData } = useSamSyncData();

  const activeProjects = projects.filter((p) => p.status !== 'Completed').length;
  const hotAccounts = accounts.filter((a) => a.isHotCustomer).length;
  const openCases = cases.filter((c) => c.isActive).length;

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>SAMSync 2.0 Workspace</h2>
          <p className="page-desc">
            Softcat Purple internal SAM operations portal mimicking <code>new_SAMSync</code> with full-page direct editing, linked Renewals/Products, and timeline attachments.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <span className="badge badge-blue">
            <ShieldCheck size={13} /> Role: {role}
          </span>
          <button
            className="btn"
            onClick={resetDemoData}
            title="Reset local browser edits back to initial sample data"
          >
            <RotateCcw size={14} /> Reset Demo Data
          </button>
        </div>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Managed Accounts</div>
          <div className="kpi-value">{accounts.length}</div>
          <div className="kpi-sub">{hotAccounts} marked as HOT Customers</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Active Consultancy</div>
          <div className="kpi-value">{activeProjects}</div>
          <div className="kpi-sub">{documents.length} Healthcheck / Buildsheet docs</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Hosted Servers</div>
          <div className="kpi-value">{servers.length}</div>
          <div className="kpi-sub">Telemetry RAG view (fixed Success logic)</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Open Support Cases</div>
          <div className="kpi-value">{openCases}</div>
          <div className="kpi-sub">Normalized boolean IsActive</div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>Workspace Guide (Mirrors oh_howto_144ac)</h3>
        </div>
        <div className="card-body">
          <div className="tabs">
            <button
              className={`tab-btn ${tab === 'welcome' ? 'active' : ''}`}
              onClick={() => setTab('welcome')}
            >
              Welcome
            </button>
            <button
              className={`tab-btn ${tab === 'howto' ? 'active' : ''}`}
              onClick={() => setTab('howto')}
            >
              How To &amp; What&apos;s Included
            </button>
          </div>

          {tab === 'welcome' ? (
            <div>
              <p>
                Click into any <strong>Account</strong>, <strong>Consultancy Project</strong>, <strong>Document</strong>, or <strong>Case</strong> to open its full-page direct-editable form. All edits, renewals, product license allocations, and comments/attachments persist automatically in your browser.
              </p>
              <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginTop: 12 }}>
                <Link className="btn btn-primary" to="/accounts">
                  <Building2 size={15} /> Open Accounts
                </Link>
                <Link className="btn" to="/consultancy">
                  <Briefcase size={15} /> Consultancy Projects
                </Link>
                <Link className="btn" to="/documents">
                  <FileText size={15} /> Documents
                </Link>
                <Link className="btn" to="/servers">
                  <Activity size={15} /> Server Overview
                </Link>
                <Link className="btn" to="/cases">
                  <Ticket size={15} /> Support Cases
                </Link>
              </div>
            </div>
          ) : (
            <ul style={{ margin: 0, paddingLeft: 18 }}>
              <li>
                <strong>Softcat Purple + Dark Mode:</strong> Use the Sun/Moon toggle in the top bar anytime.
              </li>
              <li>
                <strong>Renewals &amp; Products Linking:</strong> Open any Account &rarr; <em>Renewals</em> tab to assign specific Products and per-product license counts to each Renewal record.
              </li>
              <li>
                <strong>Dynamic Document Modules:</strong> Open any Document &rarr; toggle modules on <em>Document Details</em> to dynamically show/hide Sign-Off, Healthcheck Advice, Servers, SMACC Settings, Atlas Settings, Currency Management, Connectors, Users, and Snow Agents.
              </li>
              <li>
                <strong>In-Browser Page Studio:</strong> Admins can click <em>Edit This Page</em> in the top bar to customize any page&apos;s HTML/CSS right inside the browser.
              </li>
            </ul>
          )}
        </div>
      </div>
    </div>
  );
};
