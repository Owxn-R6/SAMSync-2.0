import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Activity, Briefcase, Building2, FileText, RotateCcw, Ticket } from 'lucide-react';
import { useSamSyncData } from '../context/SamSyncDataContext';
import { useToast } from '../context/ToastContext';

export const HomePage: React.FC = () => {
  const [tab, setTab] = useState<'welcome' | 'howto'>('welcome');
  const { accounts, projects, documents, servers, cases, resetDemoData } = useSamSyncData();
  const { showToast } = useToast();

  const activeProjects = projects.filter((p) => p.status !== 'Completed').length;
  const hotAccounts = accounts.filter((a) => a.isHotCustomer).length;
  const openCases = cases.filter((c) => c.isActive).length;

  const handleReset = () => {
    if (!window.confirm('Reset all local browser edits back to the initial sample dataset?')) return;
    resetDemoData();
    showToast('Workspace reset to initial sample data', 'info');
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>SAMSync Workspace</h1>
          <p className="page-desc">
            Internal SAM operations portal with full-page editing, linked Renewals &amp; Products, and comment attachments.
          </p>
        </div>
        <button
          type="button"
          className="btn"
          onClick={handleReset}
          title="Reset local browser edits back to initial sample data"
        >
          <RotateCcw size={14} aria-hidden="true" /> Reset Demo Data
        </button>
      </div>

      <div className="kpi-grid">
        <div className="kpi-card">
          <div className="kpi-label">Managed Accounts</div>
          <div className="kpi-value">{accounts.length}</div>
          <div className="kpi-sub">{hotAccounts} flagged as HOT customers</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Active Consultancy</div>
          <div className="kpi-value">{activeProjects}</div>
          <div className="kpi-sub">{documents.length} Healthcheck &amp; Buildsheet docs</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Hosted Servers</div>
          <div className="kpi-value">{servers.length}</div>
          <div className="kpi-sub">Hosted server health &amp; automation telemetry</div>
        </div>
        <div className="kpi-card">
          <div className="kpi-label">Open Support Cases</div>
          <div className="kpi-value">{openCases}</div>
          <div className="kpi-sub">Active support tickets across accounts</div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>Workspace Guide</h3>
        </div>
        <div className="card-body">
          <div className="tabs" role="tablist" aria-label="Workspace guide sections">
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'welcome'}
              className={`tab-btn ${tab === 'welcome' ? 'active' : ''}`}
              onClick={() => setTab('welcome')}
            >
              Quick Start
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'howto'}
              className={`tab-btn ${tab === 'howto' ? 'active' : ''}`}
              onClick={() => setTab('howto')}
            >
              How To &amp; Features
            </button>
          </div>

          {tab === 'welcome' ? (
            <div>
              <p>
                Open any <strong>Account</strong>, <strong>Consultancy Project</strong>, <strong>Document</strong>, or <strong>Case</strong> to view and edit records directly. Changes, renewals, product license allocations, and attachments save automatically in your browser.
              </p>
              <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginTop: 12 }}>
                <Link className="btn btn-primary" to="/accounts">
                  <Building2 size={15} aria-hidden="true" /> Open Accounts
                </Link>
                <Link className="btn" to="/consultancy">
                  <Briefcase size={15} aria-hidden="true" /> Consultancy Projects
                </Link>
                <Link className="btn" to="/documents">
                  <FileText size={15} aria-hidden="true" /> Documents
                </Link>
                <Link className="btn" to="/servers">
                  <Activity size={15} aria-hidden="true" /> Server Overview
                </Link>
                <Link className="btn" to="/cases">
                  <Ticket size={15} aria-hidden="true" /> Support Cases
                </Link>
              </div>
            </div>
          ) : (
            <ul style={{ margin: 0, paddingLeft: 18 }}>
              <li>
                <strong>Light &amp; Dark Mode:</strong> Switch themes anytime from the top bar.
              </li>
              <li>
                <strong>Renewals &amp; Products Linking:</strong> Open any Account &rarr; <em>Renewals</em> tab to assign specific Products and license allocations to each renewal term.
              </li>
              <li>
                <strong>Dynamic Document Sections:</strong> Open any Document &rarr; toggle modules on <em>Document Details</em> to show or hide Sign-Off, Healthcheck Advice, Servers, SMACC/Atlas Settings, Currency, Connectors, Users, and Snow Agents.
              </li>
              <li>
                <strong>In-Browser Page Studio:</strong> Admins can click <em>Edit This Page</em> in the top bar to customize page banners or create new custom workspace pages.
              </li>
            </ul>
          )}
        </div>
      </div>
    </div>
  );
};
