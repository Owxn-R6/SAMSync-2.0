import React from 'react';
import { DataModeCard } from '../components/DataModeCard';
import { AiSummariesCard } from '../components/AiSummariesCard';
import { HealthScoreCard } from '../components/HealthScoreCard';
import { OptionListsCard } from '../components/OptionListsCard';
import { SlaPoliciesCard } from '../components/SlaPoliciesCard';
import { ProjectTemplatesCard } from '../components/ProjectTemplatesCard';
import { PlaybooksCard } from '../components/PlaybooksCard';
import { AccountManagersCard } from '../components/AccountManagersCard';
import { EmailTemplatesCard } from '../components/EmailTemplatesCard';
import { RetentionCard } from '../components/RetentionCard';
import { SowApprovalCard } from '../components/SowApprovalCard';

export const SettingsPage: React.FC = () => (
  <div>
    <div className="page-header">
      <div>
        <h1>Settings</h1>
        <p>Switches that change how Sync and ORBIT behave for everyone.</p>
      </div>
    </div>
    <DataModeCard />
    <AiSummariesCard />
    <HealthScoreCard />
    <SlaPoliciesCard />
    <ProjectTemplatesCard />
    <PlaybooksCard />
    <OptionListsCard />
    <EmailTemplatesCard />
    <SowApprovalCard />
    <AccountManagersCard />
    <RetentionCard />
  </div>
);
