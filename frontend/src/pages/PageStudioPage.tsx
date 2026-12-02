import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Code2, Download, Plus, RotateCcw, Save, Trash2, Upload } from 'lucide-react';
import { useRole } from '../auth/RoleContext';
import { BUILT_IN_PAGES, usePageContent } from '../context/PageContentContext';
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
  const navigate = useNavigate();

  const [selectedRoute, setSelectedRoute] = useState<string>('/');
  const [customSlug, setCustomSlug] = useState('');
  const [customTitle, setCustomTitle] = useState('');
  const [customDesc, setCustomDesc] = useState('');
  const [editorHtml, setEditorHtml] = useState(
    overrides['/']?.customHtml ??
      `<div style="background:#eff6ff;border:1px solid #bfdbfe;border-left:4px solid #2563eb;padding:12px 14px;border-radius:6px;">\n  <strong>Workspace Notice:</strong> Edited directly in Page Studio.\n</div>`
  );
  const [editorTitle, setEditorTitle] = useState(
    overrides['/']?.title ?? BUILT_IN_PAGES[0].defaultTitle
  );
  const [editorDesc, setEditorDesc] = useState(
    overrides['/']?.description ?? BUILT_IN_PAGES[0].defaultDescription
  );
  const [statusMsg, setStatusMsg] = useState('');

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
        `<div style="background:#eff6ff;border:1px solid #bfdbfe;border-left:4px solid #2563eb;padding:12px 14px;border-radius:6px;">\n  <strong>${meta?.defaultTitle ?? 'Section'}:</strong> Custom banner added from Page Studio.\n</div>`
    );
    setStatusMsg('');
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
    setStatusMsg(`Saved in-browser customization for ${selectedRoute}`);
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
      htmlContent: `<div style="background:#ffffff;border:1px solid #e2e8f0;border-radius:8px;padding:18px;">\n  <h3 style="margin-top:0;color:#0f2744;">${customTitle.trim()}</h3>\n  <p style="color:#475569;">Edit this page anytime using the "Edit This Page" button in the top bar.</p>\n</div>`,
      updatedBy: currentUserName,
      updatedAt: new Date().toISOString().slice(0, 10),
    });
    setCustomSlug('');
    setCustomTitle('');
    setCustomDesc('');
    navigate(`/custom/${cleanSlug}`);
  };

  const handleExport = () => {
    const blob = new Blob([exportLayoutJson()], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'samsync-page-customizations.json';
    a.click();
    URL.revokeObjectURL(url);
  };

  const handleImport = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    file.text().then((txt) => {
      try {
        importLayoutJson(txt);
        setStatusMsg('Imported page customizations JSON successfully.');
      } catch {
        setStatusMsg('Invalid JSON layout file.');
      }
    });
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h2>In-Browser Page Studio</h2>
          <p className="page-desc">
            Customize built-in page banners/titles or create new internal pages using sanitized HTML &amp; CSS without touching source code.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn" onClick={handleExport}>
            <Download size={14} /> Export JSON
          </button>
          <label className="btn" style={{ cursor: 'pointer' }}>
            <Upload size={14} /> Import JSON
            <input type="file" accept=".json" hidden onChange={handleImport} />
          </label>
        </div>
      </div>

      {statusMsg && <div className="alert-info">{statusMsg}</div>}

      <div className="card">
        <div className="card-header">
          <h3>
            <Code2 size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
            Customize Built-In Pages
          </h3>
        </div>
        <div className="card-body">
          <div className="form-grid" style={{ marginBottom: 12 }}>
            <div className="form-group">
              <label>Target Route</label>
              <select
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
              <label>Display Title Override</label>
              <input
                className="input"
                value={editorTitle}
                onChange={(e) => setEditorTitle(e.target.value)}
              />
            </div>
            <div className="form-group full">
              <label>Subtitle Override</label>
              <input
                className="input"
                value={editorDesc}
                onChange={(e) => setEditorDesc(e.target.value)}
              />
            </div>
          </div>

          <div className="studio-split">
            <div>
              <div style={{ fontWeight: 700, fontSize: 12, color: 'var(--navy)', marginBottom: 6 }}>
                Custom Banner HTML / Inline CSS
              </div>
              <textarea
                className="code-editor"
                value={editorHtml}
                onChange={(e) => setEditorHtml(e.target.value)}
                spellCheck={false}
              />
            </div>
            <div>
              <div style={{ fontWeight: 700, fontSize: 12, color: 'var(--navy)', marginBottom: 6 }}>
                Live Sanitized Preview
              </div>
              <div
                className="studio-preview"
                dangerouslySetInnerHTML={{ __html: sanitizeHtml(editorHtml) }}
              />
            </div>
          </div>

          <div style={{ display: 'flex', gap: 10, marginTop: 14 }}>
            <button className="btn btn-primary" onClick={handleSaveBuiltIn}>
              <Save size={14} /> Save Customization
            </button>
            <button className="btn" onClick={() => navigate(selectedRoute)}>
              Open Page
            </button>
            {overrides[selectedRoute] && (
              <button className="btn" onClick={() => resetOverride(selectedRoute)}>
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
                <label>Page Title *</label>
                <input
                  className="input"
                  required
                  placeholder="e.g. Onboarding Checklist"
                  value={customTitle}
                  onChange={(e) => setCustomTitle(e.target.value)}
                />
              </div>
              <div className="form-group">
                <label>URL Slug *</label>
                <input
                  className="input"
                  required
                  placeholder="e.g. onboarding-checklist"
                  value={customSlug}
                  onChange={(e) => setCustomSlug(e.target.value)}
                />
              </div>
              <div className="form-group full">
                <label>Description</label>
                <input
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
                    <button className="btn" onClick={() => navigate(`/custom/${p.slug}`)}>
                      Open &amp; Edit
                    </button>
                    <button className="btn" onClick={() => deleteCustomPage(p.slug)}>
                      <Trash2 size={14} />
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
