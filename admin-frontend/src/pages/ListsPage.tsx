import React from 'react';
import { OptionListsCard } from '../components/OptionListsCard';
import { EmailTemplatesCard } from '../components/EmailTemplatesCard';
import { PlaybooksCard } from '../components/PlaybooksCard';
import { ProjectTemplatesCard } from '../components/ProjectTemplatesCard';

export const ListsPage: React.FC = () => (
  <div>
    <div className="page-header">
      <div>
        <h1>Lists &amp; templates</h1>
        <p>The choices and ready-made content Sync offers people.</p>
      </div>
    </div>
    <div id="dropdown-lists" className="anchor" tabIndex={-1}><OptionListsCard /></div>
    <div id="email-templates" className="anchor" tabIndex={-1}><EmailTemplatesCard /></div>
    <div id="playbooks" className="anchor" tabIndex={-1}><PlaybooksCard /></div>
    <div id="project-templates" className="anchor" tabIndex={-1}><ProjectTemplatesCard /></div>
  </div>
);
