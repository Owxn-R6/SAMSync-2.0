import React from 'react';
import { DataModeCard } from '../components/DataModeCard';
import { AiSummariesCard } from '../components/AiSummariesCard';
import { HealthScoreCard } from '../components/HealthScoreCard';

export const SettingsPage: React.FC = () => (
  <div>
    <div className="page-header">
      <div>
        <h1>Settings</h1>
        <p>Switches that change how SAMSync 2.0 and ORBIT behave for everyone.</p>
      </div>
    </div>
    <DataModeCard />
    <AiSummariesCard />
    <HealthScoreCard />
  </div>
);
