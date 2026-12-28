import React from 'react';
import { Link } from 'react-router-dom';
import { Download, ExternalLink } from 'lucide-react';

// The rolling release published by .github/workflows/service-monitor-msi.yml
const MSI_URL = 'https://github.com/Owxn-R6/SAMSync-2.0/releases/download/service-monitor-latest/SyncServiceMonitor-win-x64.msi';

const SILENT_INSTALL = `msiexec /i SyncServiceMonitor-win-x64.msi /qn \`
  SYNC_BASE_URL="https://sync.example.com" \`
  CLIENT_ID="cli-replace-with-client-id" \`
  CLIENT_SECRET="REPLACE_WITH_CLIENT_SECRET" \`
  SERVER_NAME="SERVER01" \`
  SERVER_ID="00000000-0000-0000-0000-000000000000" \`
  PURPOSE="SLM" \`
  APPLY_PRESET="1" \`
  INTERVAL_SECONDS="300"`;

export const ServerMonitorCard: React.FC<{ syncUrl?: string | null }> = ({ syncUrl }) => (
  <div className="card">
    <div className="card-header">
      <h2 className="card-title">Sync Service Monitor</h2>
      <a className="btn btn-primary" href={MSI_URL}>
        <Download size={14} aria-hidden="true" />
        <span>Download installer (.msi)</span>
      </a>
    </div>
    <p className="muted">A Windows agent that reports a server&apos;s health to Sync. Windows Server, run as administrator.</p>
    <ol>
      <li>
        Create an API client with the <code>servers:write</code> permission on <Link to="/api-clients">API Access</Link>.
      </li>
      <li>
        In Sync, open Estate Health, open the server and choose Download Agent Config (.json).
        {syncUrl && (
          <>
            {' '}
            <a href={`${syncUrl.replace(/\/$/, '')}/estate-health`} target="_blank" rel="noreferrer">
              Open Estate Health in Sync <ExternalLink size={12} aria-hidden="true" />
            </a>
          </>
        )}
      </li>
      <li>
        Run the installer and point it at the .json file, or install silently:
        <div className="code-block">
          <pre className="code-block-pre" tabIndex={0} aria-label="Silent install command">
            {SILENT_INSTALL}
          </pre>
        </div>
      </li>
    </ol>
  </div>
);
