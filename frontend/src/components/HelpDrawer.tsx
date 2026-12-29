import React, { useEffect } from 'react';
import { Link } from 'react-router-dom';
import { HelpCircle, X } from 'lucide-react';
import { SamSyncLogo } from './SamSyncLogo';

interface HelpDrawerProps {
  open: boolean;
  onClose: () => void;
  onShortcuts?: () => void;
}

export const HelpDrawer: React.FC<HelpDrawerProps> = ({ open, onClose, onShortcuts }) => {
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
    <div className="overlay" data-dismiss onClick={onClose}>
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
            <HelpCircle size={16} strokeWidth={1.5} aria-hidden="true" />
            <h3 id="help-drawer-title">Quick reference</h3>
          </div>
          <button type="button" className="btn-icon" aria-label="Close help drawer" onClick={onClose}>
            <X size={16} strokeWidth={1.5} />
          </button>
        </div>

        <div className="drawer-body">
          <div className="brand-band" style={{ display: 'flex', alignItems: 'center', gap: 16 }}>
            <SamSyncLogo className="drawer-logo" tone="surface" />
            <p style={{ margin: 0, fontSize: 13, lineHeight: 1.5, color: 'var(--text-secondary)' }}>
              Softcat SAM operations workbench covering customer CRM, renewals, consultancy, healthchecks, and hosted server telemetry.
            </p>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Keyboard shortcuts</h3>
            </div>
            <div className="card-body">
              <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <span>Quick jump (Customers, Projects, Cases, Pages)</span>
                  <span className="kbd">Ctrl + K</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <span>Save changes on detail workspace</span>
                  <span className="kbd">Ctrl + S</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <span>Post a note</span>
                  <span className="kbd">Ctrl + Enter</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <span>Close modals, drawers, and quick jump</span>
                  <span className="kbd">Esc</span>
                </div>
                {onShortcuts && (
                  <button type="button" className="btn btn-ghost btn-sm" onClick={onShortcuts}>
                    All shortcuts, and turn single-key ones on or off
                  </button>
                )}
              </div>
            </div>
          </div>

          <div className="card">
            <div className="card-header">
              <h3>Softcat SAM terminology</h3>
            </div>
            <div className="card-body">
              <dl style={{ margin: 0, display: 'flex', flexDirection: 'column', gap: 10 }}>
                <div>
                  <dt style={{ fontWeight: 700 }}>HOT Customer</dt>
                  <dd style={{ margin: '2px 0 0', color: 'var(--muted)', fontSize: 13 }}>
                    High-priority operational escalation flag that surfaces an escalation tab and pins the customer to the Home triage queue.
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
              <h3>Role-based access</h3>
            </div>
            <div className="card-body">
              <p style={{ margin: 0, fontSize: 13, color: 'var(--muted)' }}>
                Use the <strong>Role</strong> selector in the top bar during local preview to verify permissions across <code>Admin</code>, <code>Consultant</code>, <code>Support</code>, <code>CJT</code> (financials), and <code>ReadOnly</code>.
              </p>
            </div>
          </div>

          <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
            <Link to="/help" className="btn btn-primary btn-sm" onClick={onClose}>
              Open full help &amp; cheat sheets
            </Link>
          </div>
        </div>
      </div>
    </div>
  );
};
