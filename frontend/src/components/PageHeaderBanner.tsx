import React, { useEffect, useState } from 'react';
import { Code2, RotateCcw, Save, X } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { BUILT_IN_PAGES, usePageContent } from '../context/PageContentContext';
import { sanitizeHtml } from '../utils/sanitizeHtml';

interface PageEditorDrawerProps {
  routePath: string;
  open: boolean;
  onClose: () => void;
}

export const PageEditorDrawer: React.FC<PageEditorDrawerProps> = ({ routePath, open, onClose }) => {
  const { currentUserName, can } = useRole();
  const { getOverride, saveOverride, resetOverride, customPages, saveCustomPage } =
    usePageContent();

  const isCustomRoute = routePath.startsWith('/custom/');
  const customSlug = isCustomRoute ? routePath.replace('/custom/', '') : '';
  const customPage = isCustomRoute ? customPages.find((p) => p.slug === customSlug) : undefined;
  const builtInMeta = BUILT_IN_PAGES.find((p) => p.routePath === routePath);
  const existingOverride = getOverride(routePath);

  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [htmlCode, setHtmlCode] = useState('');

  useEffect(() => {
    if (!open) return;
    if (customPage) {
      setTitle(customPage.title);
      setDescription(customPage.description);
      setHtmlCode(customPage.htmlContent);
    } else {
      setTitle(existingOverride?.title ?? builtInMeta?.defaultTitle ?? 'Workspace Page');
      setDescription(existingOverride?.description ?? builtInMeta?.defaultDescription ?? '');
      setHtmlCode(
        existingOverride?.customHtml ??
          `<div style="background:#eff6ff;border:1px solid #bfdbfe;border-left:4px solid #2563eb;padding:10px 14px;border-radius:6px;margin-bottom:14px;">\n  <strong>Notice:</strong> Custom HTML block edited in-browser.\n</div>`
      );
    }
  }, [open, routePath, customPage, existingOverride, builtInMeta]);

  if (!open || !can('pages:edit')) return null;

  const safePreview = sanitizeHtml(htmlCode);

  const handleSave = () => {
    const today = new Date().toISOString().slice(0, 10);
    if (customPage) {
      saveCustomPage({
        ...customPage,
        title: title.trim() || customPage.title,
        description: description.trim(),
        htmlContent: sanitizeHtml(htmlCode),
        updatedBy: currentUserName,
        updatedAt: today,
      });
    } else {
      saveOverride({
        routePath,
        title: title.trim() || builtInMeta?.defaultTitle || 'Page',
        description: description.trim(),
        customHtml: sanitizeHtml(htmlCode),
        updatedBy: currentUserName,
        updatedAt: today,
      });
    }
    onClose();
  };

  return (
    <div className="overlay" onClick={onClose}>
      <div className="drawer" style={{ width: 'min(920px, 96vw)' }} onClick={(e) => e.stopPropagation()}>
        <div className="drawer-header">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <Code2 size={18} />
            <h3>In-Browser Page Editor &mdash; {routePath}</h3>
          </div>
          <button className="btn-icon" onClick={onClose}>
            <X size={18} />
          </button>
        </div>

        <div className="drawer-body">
          <div className="alert-info">
            Edit the page title, subtitle, or add custom HTML/CSS directly inside the browser. For security audit compliance, executable scripts and event handlers are automatically stripped.
          </div>

          <div className="form-grid" style={{ marginBottom: 14 }}>
            <div className="form-group">
              <label>Page Title</label>
              <input className="input" value={title} onChange={(e) => setTitle(e.target.value)} />
            </div>
            <div className="form-group">
              <label>Page Subtitle / Banner Note</label>
              <input
                className="input"
                value={description}
                onChange={(e) => setDescription(e.target.value)}
              />
            </div>
          </div>

          <div className="studio-split">
            <div>
              <div style={{ fontWeight: 700, fontSize: 12, color: 'var(--navy)', marginBottom: 6 }}>
                HTML / Inline CSS Source
              </div>
              <textarea
                className="code-editor"
                value={htmlCode}
                onChange={(e) => setHtmlCode(e.target.value)}
                spellCheck={false}
              />
            </div>
            <div>
              <div style={{ fontWeight: 700, fontSize: 12, color: 'var(--navy)', marginBottom: 6 }}>
                Live Sanitized Preview
              </div>
              <div
                className="studio-preview"
                dangerouslySetInnerHTML={{ __html: safePreview || '<span style="color:#94a3b8;">(Empty block)</span>' }}
              />
            </div>
          </div>
        </div>

        <div className="modal-footer">
          {!isCustomRoute && existingOverride && (
            <button
              type="button"
              className="btn"
              onClick={() => {
                resetOverride(routePath);
                onClose();
              }}
            >
              <RotateCcw size={14} /> Reset Page to Default
            </button>
          )}
          <button type="button" className="btn" onClick={onClose}>
            Cancel
          </button>
          <button type="button" className="btn btn-primary" onClick={handleSave}>
            <Save size={14} /> Save Changes
          </button>
        </div>
      </div>
    </div>
  );
};

export const PageOverrideBanner: React.FC<{ routePath: string }> = ({ routePath }) => {
  const { getOverride } = usePageContent();
  const override = getOverride(routePath);
  if (!override) return null;

  const safeHtml = sanitizeHtml(override.customHtml);

  return (
    <div style={{ marginBottom: 16 }}>
      {(override.title || override.description) && (
        <div
          style={{
            fontSize: 12,
            color: 'var(--muted)',
            marginBottom: safeHtml ? 8 : 0,
          }}
        >
          <strong>{override.title}</strong>
          {override.description ? ` — ${override.description}` : ''}{' '}
          <span>(Customized in-browser by {override.updatedBy})</span>
        </div>
      )}
      {safeHtml && <div dangerouslySetInnerHTML={{ __html: safeHtml }} />}
    </div>
  );
};
