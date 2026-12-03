import React, { useEffect } from 'react';
import { HelpCircle, Keyboard, BookOpen, Shield, X } from 'lucide-react';
import samSyncLogo from '../assets/samsync-logo.png';

interface HelpDrawerProps {
  open: boolean;
  onClose: () => void;
}

export const HelpDrawer: React.FC<HelpDrawerProps> = ({ open, onClose }) => {
  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [open, onClose]);

  if (!open) return null;

  return (
    <div className="overlay" onClick={onClose}>
      <div
        className="drawer"
        role="dialog"
        aria-modal="true"
        aria-labelledby="help-drawer-title"
        style={{ width: 'min(520px, 95vw)' }}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="drawer-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <HelpCircle size={18} aria-hidden="true" />
            <h3 id="help-drawer-title">SAMSync Quick Reference</h3>
          </div>
          <button type="button" className="btn-icon" aria-label="Close help drawer" onClick={onClose}>
            <X size={18} />
          </button>
        </div>

        <div className="drawer-body">
          <div className="brand-band" style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
            <img src={samSyncLogo} alt="SAMSync" style={{ height: 30, width: 'auto', flexShrink: 0 }} />
            <p style={{ margin: 0, fontSize: 12.5, lineHeight: 1.45, color: '#ebdfff' }}>
              Softcat SAM Operations Cockpit &mdash; unified CRM, renewals, consultancy, healthchecks, and hosted server telemetry.
            </p>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>
                <Keyboard size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                Keyboard Shortcuts
              </h3>
            </div>
            <div className="card-body">
              <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                  <span>Quick Jump (Accounts, Projects, Cases, Pages)</span>
                  <span className="kbd">Ctrl + K</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                  <span>Save Changes on Detail Workspace</span>
                  <span className="kbd">Ctrl + S</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                  <span>Post Comment in Timeline</span>
                  <span className="kbd">Ctrl + Enter</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between' }}>
                  <span>Close Modals, Drawers &amp; Quick Jump</span>
                  <span className="kbd">Esc</span>
                </div>
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>
                <BookOpen size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                Softcat SAM Terminology
              </h3>
            </div>
            <div className="card-body">
              <dl style={{ margin: 0, display: 'flex', flexDirection: 'column', gap: 10 }}>
                <div>
                  <dt style={{ fontWeight: 700 }}>HOT Customer</dt>
                  <dd style={{ margin: '2px 0 0', color: 'var(--muted)', fontSize: 13 }}>
                    High-priority operational escalation flag that surfaces an escalation tab and pins the account to the Home triage queue.
                  </dd>
                </div>
                <div>
                  <dt style={{ fontWeight: 700 }}>OREF (Order Reference)</dt>
                  <dd style={{ margin: '2px 0 0', color: 'var(--muted)', fontSize: 13 }}>
                    Softcat commercial order reference linking chargeable consultancy projects and customer product entitlements.
                  </dd>
                </div>
                <div>
                  <dt style={{ fontWeight: 700 }}>ITXM Specialist</dt>
                  <dd style={{ margin: '2px 0 0', color: 'var(--muted)', fontSize: 13 }}>
                    IT Experience Management specialist aligned with the customer&apos;s ServiceNow and SAM delivery team.
                  </dd>
                </div>
                <div>
                  <dt style={{ fontWeight: 700 }}>SMACC &amp; Atlas Modules</dt>
                  <dd style={{ margin: '2px 0 0', color: 'var(--muted)', fontSize: 13 }}>
                    Modular Healthcheck &amp; Buildsheet sections toggled per document (Sign-Off, Snow Servers, Connectors, Agents, Currency, Recommendations).
                  </dd>
                </div>
              </dl>
            </div>
          </div>

          <div className="card" style={{ marginBottom: 0 }}>
            <div className="card-header">
              <h3>
                <Shield size={14} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
                Role-Based Access (RBAC)
              </h3>
            </div>
            <div className="card-body">
              <p style={{ margin: 0, fontSize: 13, color: 'var(--muted)' }}>
                Use the <strong>Role</strong> selector in the top bar during local preview to verify permissions across <code>Admin</code>, <code>Consultant</code>, <code>Support</code>, <code>CJT</code> (financials), and <code>ReadOnly</code>.
              </p>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
};
