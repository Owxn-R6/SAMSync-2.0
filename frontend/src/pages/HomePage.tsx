import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Activity, Briefcase, Building2, FileText, ShieldCheck, Ticket } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import {
  mockAccounts,
  mockCases,
  mockDocuments,
  mockProjects,
  mockServers,
} from '../data/mockData';

export const HomePage: React.FC = () => {
  const [tab, setTab] = useState<'welcome' | 'howto'>('welcome');
  const { role } = useRole();

  const activeProjects = mockProjects.filter((p) => p.status !== 'Completed').length;
  const hotAccounts = mockAccounts.filter((a) => a.isHotCustomer).length;
  const openCases = mockCases.filter((c) => c.isActive).length;

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>SAMSync 2.0 Workspace</h2>
          <p className="page-desc">
            Unified internal SAM operations portal mimicking <code>new_SAMSync</code> (Power Platform v1.1.0.6) without external connectors or automation flows.
          </p>
        </div>
        <span className="badge badge-blue">
          <ShieldCheck size={13} /> Active Role: {role}
        </span>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Managed Accounts</div>
          <div className="kpi-value">{mockAccounts.length}</div>
          <div className="kpi-sub">{hotAccounts} marked as HOT Customers</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Active Consultancy</div>
          <div className="kpi-value">{activeProjects}</div>
          <div className="kpi-sub">{mockDocuments.length} Healthcheck / Buildsheet docs</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Hosted Servers</div>
          <div className="kpi-value">{mockServers.length}</div>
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
              How To &amp; Migration Notes
            </button>
          </div>

          {tab === 'welcome' ? (
            <div>
              <p>
                Welcome to the <strong>SAMSync 2.0</strong> local web application frame. Every navigation item on the left maps directly to the 10 subareas of <code>new_SAMSync</code> plus the <code>Server Overview</code> monitoring console.
              </p>
              <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginTop: 12 }}>
                <Link className="btn btn-primary" to="/accounts">
                  <Building2 size={15} /> Open Accounts
                </Link>
                <Link className="btn" to="/consultancy">
                  <Briefcase size={15} /> Consultancy Projects
                </Link>
                <Link className="btn" to="/documents">
                  <FileText size={15} /> Buildsheets &amp; Healthchecks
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
                <strong>Test RBAC with the Top-Right Role Switcher:</strong> Switch between <code>Admin</code>, <code>Consultant</code>, <code>Support</code>, <code>CJT</code>, and <code>ReadOnly</code> to see buttons, financial columns, and edit actions enforce server-aligned permissions.
              </li>
              <li>
                <strong>Conditional Form Logic Migrated to React:</strong> Open any Account to see the conditional <em>HOT Customer</em> tab (replacing <code>oh_HideHotTab</code>), any Consultancy Project for conditional <em>Order Details</em> (replacing <code>oh_HideOrderDetails</code>), or any Document for interactive 12-section toggles (replacing <code>oh_DocumentTabToggle</code>).
              </li>
              <li>
                <strong>Intentional Baseline Scope:</strong> Automation flows, PDF rendering workers, and third-party API connections (ServiceNow, SharePoint, Flexera) are intentionally stubbed/excluded while we shape the core UI frame.
              </li>
            </ul>
          )}
        </div>
      </div>
    </div>
  );
};
