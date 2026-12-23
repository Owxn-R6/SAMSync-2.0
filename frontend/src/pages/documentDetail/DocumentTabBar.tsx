import React from 'react';
import type { SamDocument } from '../../types';
import type { DocTab } from './shared';

interface Props {
  draft: SamDocument;
  tab: DocTab;
  setTab: (tab: DocTab) => void;
  snapshotCount: number;
  handleOpenPreview: () => void;
  loadSnapshots: () => Promise<void>;
}

/** Fixed tabs, then one per module switched on in the document. */
export const DocumentTabBar: React.FC<Props> = ({
  draft,
  tab,
  setTab,
  snapshotCount,
  handleOpenPreview,
  loadSnapshots,
}) => (
  <div className="tabs">
    <button className={`tab-btn ${tab === 'details' ? 'active' : ''}`} onClick={() => setTab('details')}>
      Document Details
    </button>
    <button className={`tab-btn ${tab === 'preview' ? 'active' : ''}`} onClick={handleOpenPreview}>
      Live A4 Preview
    </button>
    <button
      className={`tab-btn ${tab === 'history' ? 'active' : ''}`}
      onClick={() => {
        setTab('history');
        void loadSnapshots();
      }}
    >
      Version History ({snapshotCount})
    </button>
    {draft.sections.includeSignOff && (
      <button className={`tab-btn ${tab === 'signoff' ? 'active' : ''}`} onClick={() => setTab('signoff')}>
        Sign-Off
      </button>
    )}
    {draft.sections.includeCustomerOverview && (
      <button className={`tab-btn ${tab === 'overview' ? 'active' : ''}`} onClick={() => setTab('overview')}>
        Customer Overview
      </button>
    )}
    {draft.sections.includeHealthcheckAdvice && (
      <button className={`tab-btn ${tab === 'advice' ? 'active' : ''}`} onClick={() => setTab('advice')}>
        Healthcheck Advice
      </button>
    )}
    {draft.sections.includeSnowServers && (
      <button className={`tab-btn ${tab === 'servers' ? 'active' : ''}`} onClick={() => setTab('servers')}>
        Servers
      </button>
    )}
    {draft.sections.includeSmaccSettings && (
      <button className={`tab-btn ${tab === 'smacc' ? 'active' : ''}`} onClick={() => setTab('smacc')}>
        SMACC Settings
      </button>
    )}
    {draft.sections.includeCurrencyManagement && (
      <button className={`tab-btn ${tab === 'currency' ? 'active' : ''}`} onClick={() => setTab('currency')}>
        Currency Management
      </button>
    )}
    {draft.sections.includeAtlasPlatformSettings && (
      <button className={`tab-btn ${tab === 'atlas' ? 'active' : ''}`} onClick={() => setTab('atlas')}>
        Atlas Settings
      </button>
    )}
    {draft.sections.includeSimConnectors && (
      <button className={`tab-btn ${tab === 'connectors' ? 'active' : ''}`} onClick={() => setTab('connectors')}>
        Connectors
      </button>
    )}
    {draft.sections.includeUsers && (
      <button className={`tab-btn ${tab === 'users' ? 'active' : ''}`} onClick={() => setTab('users')}>
        Users
      </button>
    )}
    {draft.sections.includeSnowAgents && (
      <button className={`tab-btn ${tab === 'agents' ? 'active' : ''}`} onClick={() => setTab('agents')}>
        Snow Agents
      </button>
    )}
    {draft.sections.includePlatformUtilisation && (
      <button className={`tab-btn ${tab === 'utilisation' ? 'active' : ''}`} onClick={() => setTab('utilisation')}>
        Platform Utilisation
      </button>
    )}
    {draft.sections.includeAdditionalModules && (
      <button className={`tab-btn ${tab === 'modules' ? 'active' : ''}`} onClick={() => setTab('modules')}>
        Additional Modules
      </button>
    )}
  </div>
);
