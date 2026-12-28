import React from 'react';
import { DataModeCard } from '../components/DataModeCard';
import { AiSummariesCard } from '../components/AiSummariesCard';
import { HealthScoreCard } from '../components/HealthScoreCard';
import { SlaPoliciesCard } from '../components/SlaPoliciesCard';
import { AccountManagersCard } from '../components/AccountManagersCard';
import { RetentionCard } from '../components/RetentionCard';
import { SowApprovalCard } from '../components/SowApprovalCard';
import { NotificationDeliveryCard } from '../components/NotificationDeliveryCard';

export const SettingsPage: React.FC = () => (
  <div>
    <div className="page-header">
      <div>
        <h1>Settings</h1>
        <p>Switches that change how Sync and ORBIT behave for everyone.</p>
      </div>
    </div>
    <div id="data-mode" className="anchor" tabIndex={-1}><DataModeCard /></div>
    <div id="ai-summaries" className="anchor" tabIndex={-1}><AiSummariesCard /></div>
    <div id="retention" className="anchor" tabIndex={-1}><RetentionCard /></div>
    <div id="sow-approval" className="anchor" tabIndex={-1}><SowApprovalCard /></div>
    <div id="sla-policies" className="anchor" tabIndex={-1}><SlaPoliciesCard /></div>
    <div id="health-score" className="anchor" tabIndex={-1}><HealthScoreCard /></div>
    <div id="account-managers" className="anchor" tabIndex={-1}><AccountManagersCard /></div>
    <div id="notification-delivery" className="anchor" tabIndex={-1}><NotificationDeliveryCard /></div>
  </div>
);
