import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Code2, Download, Plus, RotateCcw, Save, Trash2, Upload } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { BUILT_IN_PAGES, usePageContent } from '../context/PageContentContext';
import { useToast } from '../context/ToastContext';
import { sanitizeHtml } from '../utils/sanitizeHtml';

export const PageStudioPage: React.FC = () => {
  const { can, currentUserName } = useRole();
  const {
    overrides,
    customPages,
    saveOverride,
    resetOverride,
    saveCustomPage,
    deleteCustomPage,
    exportLayoutJson,
    importLayoutJson,
  } = usePageContent();
  const { showToast } = useToast();
  const navigate = useNavigate();

  const [selectedRoute, setSelectedRoute] = useState<string>('/');
  const [customSlug, setCustomSlug] = useState('');
  const [customTitle, setCustomTitle] = useState('');
  const [customDesc, setCustomDesc] = useState('');
  const [editorHtml, setEditorHtml] = useState(
    overrides['/']?.customHtml ??
      `<div style="background:var(--info-bg);border:1px solid var(--info-border);padding:12px 14px;border-radius:6px;color:var(--info-fg);">\n  <strong>Workspace Notice:</strong> Edited directly in Page Studio.\n</div>`
  );
  const [editorTitle, setEditorTitle] = useState(
    overrides['/']?.title ?? BUILT_IN_PAGES[0].defaultTitle
  );
  const [editorDesc, setEditorDesc] = useState(
    overrides['/']?.description ?? BUILT_IN_PAGES[0].defaultDescription
  );
  const [errorMsg, setErrorMsg] = useState('');

  if (!can('pages:edit')) {
    return (
      <div className="alert-info">
        <strong>Access Restricted:</strong> Switch the Dev Role in the top bar to <code>Admin</code> to edit pages in-browser via Page Studio.
      </div>
    );
  }

  const handleSelectBuiltIn = (routePath: string) => {
    setSelectedRoute(routePath);
    const ov = overrides[routePath];
    const meta = BUILT_IN_PAGES.find((p) => p.routePath === routePath);
    setEditorTitle(ov?.title ?? meta?.defaultTitle ?? '');
    setEditorDesc(ov?.description ?? meta?.defaultDescription ?? '');
    setEditorHtml(
      ov?.customHtml ??
        `<div style="background:var(--info-bg);border:1px solid var(--info-border);padding:12px 14px;border-radius:6px;color:var(--info-fg);">\n  <strong>${meta?.defaultTitle ?? 'Section'}:</strong> Custom banner added from Page Studio.\n</div>`
    );
    setErrorMsg('');
  };

  const handleSaveBuiltIn = () => {
    saveOverride({
      routePath: selectedRoute,
      title: editorTitle.trim(),
      description: editorDesc.trim(),
      customHtml: sanitizeHtml(editorHtml),
      updatedBy: currentUserName,
      updatedAt: new Date().toISOString().slice(0, 10),
    });
    setErrorMsg('');
    showToast(`Saved customization for ${selectedRoute}`);
  };

  const handleResetBuiltIn = () => {
    if (!window.confirm(`Reset "${selectedRoute}" to its default title and layout?`)) return;
    resetOverride(selectedRoute);
    const meta = BUILT_IN_PAGES.find((p) => p.routePath === selectedRoute);
    setEditorTitle(meta?.defaultTitle ?? '');
    setEditorDesc(meta?.defaultDescription ?? '');
    showToast(`Reset ${selectedRoute} to default`, 'info');
  };

  const handleCreateCustom = (e: React.FormEvent) => {
    e.preventDefault();
    const cleanSlug = customSlug
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9-]+/g, '-')
      .replace(/^-|-$/g, '');
    if (!cleanSlug || !customTitle.trim()) return;

    saveCustomPage({
      slug: cleanSlug,
      title: customTitle.trim(),
      description: customDesc.trim() || 'Custom internal page',
      htmlContent: `<div style="background:var(--surface);border:1px solid var(--border);border-radius:8px;padding:18px;">\n  <h3 style="margin-top:0;color:var(--text);">${customTitle.trim()}</h3>\n  <p style="color:var(--muted);">Edit this page anytime using the "Edit This Page" button in the top bar.</p>\n</div>`,
      updatedBy: currentUserName,
      updatedAt: new Date().toISOString().slice(0, 10),
    });
    setCustomSlug('');
    setCustomTitle('');
    setCustomDesc('');
    showToast(`Created custom page "/custom/${cleanSlug}"`);
    navigate(`/custom/${cleanSlug}`);
  };

  const handleDeleteCustom = (slug: string, title: string) => {
    if (!window.confirm(`Delete custom page "${title}"? This cannot be undone.`)) return;
    deleteCustomPage(slug);
    showToast(`Deleted custom page "${title}"`, 'info');
  };

  const handleExport = () => {
    const blob = new Blob([exportLayoutJson()], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'samsync-page-customizations.json';
    a.click();
    URL.revokeObjectURL(url);
    showToast('Exported page customizations JSON');
  };

  const handleImport = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;
    file.text().then((txt) => {
      try {
        importLayoutJson(txt);
        setErrorMsg('');
        showToast('Imported page customizations JSON');
      } catch {
        setErrorMsg('Invalid JSON layout file. Please select a valid Page Studio export.');
      }
    });
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>In-Browser Page Studio</h1>
          <p className="page-desc">
            Customize built-in page banners and titles or create new internal pages using sanitized HTML &amp; CSS without touching source code.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button type="button" className="btn" onClick={handleExport}>
            <Download size={14} /> Export JSON
          </button>
          <label className="btn" style={{ cursor: 'pointer' }}>
            <Upload size={14} /> Import JSON
            <input type="file" accept=".json" hidden onChange={handleImport} />
          </label>
        </div>
      </div>

      {errorMsg && (
        <div className="alert-error" role="alert">
          {errorMsg}
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3>
            <Code2 size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} aria-hidden="true" />
            Customize Built-In Pages
          </h3>
        </div>
        <div className="card-body">
          <div className="form-grid" style={{ marginBottom: 12 }}>
            <div className="form-group">
              <label htmlFor="studio-route">Target Route</label>
              <select
                id="studio-route"
                className="select"
                value={selectedRoute}
                onChange={(e) => handleSelectBuiltIn(e.target.value)}
              >
                {BUILT_IN_PAGES.map((p) => (
                  <option key={p.routePath} value={p.routePath}>
                    {p.defaultTitle} ({p.routePath}) {overrides[p.routePath] ? '★ Customized' : ''}
                  </option>
                ))}
              </select>
            </div>
            <div className="form-group">
              <label htmlFor="studio-title">Display Title Override</label>
              <input
                id="studio-title"
                className="input"
                value={editorTitle}
                onChange={(e) => setEditorTitle(e.target.value)}
              />
            </div>
            <div className="form-group full">
              <label htmlFor="studio-desc">Subtitle Override</label>
              <input
                id="studio-desc"
                className="input"
                value={editorDesc}
                onChange={(e) => setEditorDesc(e.target.value)}
              />
            </div>
          </div>

          <div className="studio-split">
            <div>
              <label
                htmlFor="studio-html"
                style={{ display: 'block', fontWeight: 700, fontSize: 12, color: 'var(--text)', marginBottom: 6 }}
              >
                Custom Banner HTML / Inline CSS
              </label>
              <textarea
                id="studio-html"
                className="code-editor"
                value={editorHtml}
                onChange={(e) => setEditorHtml(e.target.value)}
                spellCheck={false}
              />
            </div>
            <div>
              <div style={{ fontWeight: 700, fontSize: 12, color: 'var(--text)', marginBottom: 6 }}>
                Live Sanitized Preview
              </div>
              <div
                className="studio-preview"
                dangerouslySetInnerHTML={{ __html: sanitizeHtml(editorHtml) }}
              />
            </div>
          </div>

          <div style={{ display: 'flex', gap: 10, marginTop: 14, flexWrap: 'wrap' }}>
            <button type="button" className="btn btn-primary" onClick={handleSaveBuiltIn}>
              <Save size={14} /> Save Customization
            </button>
            <button type="button" className="btn" onClick={() => navigate(selectedRoute)}>
              Open Page
            </button>
            {overrides[selectedRoute] && (
              <button type="button" className="btn btn-danger" onClick={handleResetBuiltIn}>
                <RotateCcw size={14} /> Reset Default
              </button>
            )}
          </div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <h3>Create &amp; Manage Custom Pages</h3>
        </div>
        <div className="card-body">
          <form onSubmit={handleCreateCustom} style={{ marginBottom: 16 }}>
            <div className="form-grid">
              <div className="form-group">
                <label htmlFor="custom-page-title">Page Title *</label>
                <input
                  id="custom-page-title"
                  className="input"
                  required
                  placeholder="e.g. Onboarding Checklist"
                  value={customTitle}
                  onChange={(e) => setCustomTitle(e.target.value)}
                />
              </div>
              <div className="form-group">
                <label htmlFor="custom-page-slug">URL Slug *</label>
                <input
                  id="custom-page-slug"
                  className="input"
                  required
                  placeholder="e.g. onboarding-checklist"
                  value={customSlug}
                  onChange={(e) => setCustomSlug(e.target.value)}
                />
              </div>
              <div className="form-group full">
                <label htmlFor="custom-page-desc">Description</label>
                <input
                  id="custom-page-desc"
                  className="input"
                  placeholder="Short summary shown at top of page"
                  value={customDesc}
                  onChange={(e) => setCustomDesc(e.target.value)}
                />
              </div>
            </div>
            <button type="submit" className="btn btn-primary" style={{ marginTop: 12 }}>
              <Plus size={14} /> Create Custom Page
            </button>
          </form>

          <table className="data-table">
            <thead>
              <tr>
                <th>Title</th>
                <th>URL</th>
                <th>Last Updated</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {customPages.map((p) => (
                <tr key={p.slug}>
                  <td style={{ fontWeight: 600 }}>{p.title}</td>
                  <td>
                    <code>/custom/{p.slug}</code>
                  </td>
                  <td>
                    {p.updatedAt} ({p.updatedBy})
                  </td>
                  <td style={{ display: 'flex', gap: 8 }}>
                    <button type="button" className="btn" onClick={() => navigate(`/custom/${p.slug}`)}>
                      Open &amp; Edit
                    </button>
                    <button
                      type="button"
                      className="btn btn-danger"
                      aria-label={`Delete custom page ${p.title}`}
                      onClick={() => handleDeleteCustom(p.slug, p.title)}
                    >
                      <Trash2 size={14} /> Delete
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
};
