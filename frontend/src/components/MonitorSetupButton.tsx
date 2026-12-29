import React, { useState } from 'react';
import { KeyRound } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { downloadMonitorSetup } from '../utils/serverHealth';
import { confirmDialog } from './confirmDialog';

export const MonitorSetupButton: React.FC<{ serverId: string; serverName: string }> = ({ serverId, serverName }) => {
  const { role } = useRole();
  const { showToast } = useToast();
  const [busy, setBusy] = useState(false);

  const make = async () => {
    const ok = await confirmDialog({
      title: `Make a monitor setup file for ${serverName}?`,
      message: "This creates a new sign-in for this server's monitor and stops any older one. The file is shown once.",
      confirmLabel: 'Create and download',
    });
    if (!ok) return;
    setBusy(true);
    try {
      await downloadMonitorSetup(serverId, serverName, role);
      showToast('Setup file downloaded. It holds a secret: delete it once the monitor is set up.');
    } catch (err) {
      showToast(err instanceof Error ? err.message : 'Could not make the setup file.', 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <button type="button" className="btn" disabled={busy} onClick={() => void make()}>
      <KeyRound size={14} aria-hidden="true" /> Monitor setup file
    </button>
  );
};
