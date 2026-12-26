import React, { useEffect, useState } from 'react';
import { FileDown, X } from 'lucide-react';
import { apiJson, postBlob } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { Combobox } from './Combobox';

interface PrerequisiteOptionDto {
  key: string;
  label: string;
  description: string;
  requirements: string[];
}

interface TechnicalPrerequisitesOptionsDto {
  platforms: PrerequisiteOptionDto[];
  connectors: PrerequisiteOptionDto[];
  localComponents: PrerequisiteOptionDto[];
}

interface Props {
  projectId: string;
  projectName: string;
  customerName: string;
  orderReference?: string;
  sowName?: string;
  accountPlatform?: string;
  onClose: () => void;
}

function matchInitialPlatform(platforms: PrerequisiteOptionDto[], accountPlatform?: string): string {
  const raw = accountPlatform?.trim().toLowerCase();
  if (!raw) return '';
  if (raw === 'slm') return platforms.find((p) => p.key === 'snow-license-manager')?.key ?? '';
  if (raw.includes('flexera')) return platforms.find((p) => p.key === 'flexera')?.key ?? '';
  return (
    platforms.find((p) => p.key.toLowerCase() === raw || p.label.toLowerCase() === raw)?.key ?? ''
  );
}

export const TechnicalPrerequisitesModal: React.FC<Props> = ({
  projectId,
  projectName,
  customerName,
  orderReference,
  sowName,
  accountPlatform,
  onClose,
}) => {
  const { role } = useRole();
  const { showToast } = useToast();
  const [options, setOptions] = useState<TechnicalPrerequisitesOptionsDto | null>(null);
  const [loadError, setLoadError] = useState('');
  const [submitError, setSubmitError] = useState('');
  const [platform, setPlatform] = useState('');
  const [connectors, setConnectors] = useState<string[]>([]);
  const [localComponents, setLocalComponents] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let cancelled = false;
    apiJson<TechnicalPrerequisitesOptionsDto>('/document-generation/prerequisites/options', role)
      .then((res) => {
        if (cancelled) return;
        setOptions(res);
        setPlatform((prev) => prev || matchInitialPlatform(res.platforms, accountPlatform));
      })
      .catch((err) => {
        if (cancelled) return;
        setLoadError(err instanceof Error ? err.message : 'Unable to load prerequisite options.');
      });
    return () => {
      cancelled = true;
    };
  }, [accountPlatform, role]);

  const toggle = (setList: React.Dispatch<React.SetStateAction<string[]>>, key: string) => {
    setList((prev) => (prev.includes(key) ? prev.filter((item) => item !== key) : [...prev, key]));
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (busy || !options) return;
    setBusy(true);
    setSubmitError('');
    try {
      const { blob, filename } = await postBlob(
        `/document-generation/projects/${encodeURIComponent(projectId)}/prerequisites-pdf`,
        role,
        {
          platform: platform || null,
          connectors,
          localComponents,
          sowTitle: sowName || null,
        }
      );
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = filename || `${projectName}-technical-prerequisites.pdf`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      showToast('Downloaded technical prerequisites PDF');
      onClose();
    } catch (err) {
      const msg = err instanceof Error ? err.message : 'Failed to generate technical prerequisites PDF.';
      setSubmitError(msg);
      showToast(msg, 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="overlay-center" data-dismiss onClick={onClose}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby="tech-prereq-title"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="modal-header">
          <h3 id="tech-prereq-title">Technical prerequisites (PDF)</h3>
          <button type="button" className="btn-icon" aria-label="Close" onClick={onClose}>
            <X size={18} />
          </button>
        </div>
        <form onSubmit={handleSubmit}>
          <div className="modal-body">
            <p className="page-desc" style={{ marginTop: 0 }}>
              <strong>{customerName}</strong> — {projectName}
              {orderReference ? ` (${orderReference})` : ''}
              {sowName ? ` · SOW: ${sowName}` : ''}. Only selected items are included in the PDF.
            </p>

            {loadError && (
              <div className="alert-error" role="alert" style={{ marginBottom: 12 }}>
                {loadError}
              </div>
            )}
            {submitError && (
              <div className="alert-error" role="alert" style={{ marginBottom: 12 }}>
                {submitError}
              </div>
            )}

            {!options && !loadError ? (
              <p style={{ color: 'var(--muted)' }}>Loading prerequisite options…</p>
            ) : (
              options && (
                <>
                  <div className="form-group full" style={{ marginBottom: 14 }}>
                    <label htmlFor="prereq-platform">Platform</label>
                    <Combobox
                      id="prereq-platform"
                      className="select"
                      value={platform}
                      onChange={(e) => setPlatform(e.target.value)}
                    >
                      <option value="">General only (no platform selected)</option>
                      {options.platforms.map((p) => (
                        <option key={p.key} value={p.key}>
                          {p.label}
                        </option>
                      ))}
                    </Combobox>
                  </div>

                  <fieldset style={{ border: 'none', padding: 0, margin: '0 0 14px' }}>
                    <legend style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>Connectors</legend>
                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(210px, 1fr))', gap: 6 }}>
                      {options.connectors.map((c) => (
                        <label key={c.key} style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                          <input
                            type="checkbox"
                            checked={connectors.includes(c.key)}
                            onChange={() => toggle(setConnectors, c.key)}
                          />
                          {c.label}
                        </label>
                      ))}
                    </div>
                  </fieldset>

                  <fieldset style={{ border: 'none', padding: 0, margin: 0 }}>
                    <legend style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>
                      Local applications &amp; servers
                    </legend>
                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(210px, 1fr))', gap: 6 }}>
                      {options.localComponents.map((lc) => (
                        <label key={lc.key} style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 13 }}>
                          <input
                            type="checkbox"
                            checked={localComponents.includes(lc.key)}
                            onChange={() => toggle(setLocalComponents, lc.key)}
                          />
                          {lc.label}
                        </label>
                      ))}
                    </div>
                  </fieldset>
                </>
              )
            )}
          </div>
          <div className="modal-footer">
            <button type="button" className="btn" onClick={onClose}>
              Cancel
            </button>
            <button type="submit" className="btn btn-primary" disabled={busy || !options}>
              <FileDown size={14} /> {busy ? 'Generating...' : 'Download PDF'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
