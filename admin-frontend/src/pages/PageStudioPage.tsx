import React, { useEffect, useState, useCallback } from 'react';
import { Code2, Plus, RotateCcw, Save, Trash2 } from 'lucide-react';
import { adminApi, ApiError } from '../api/adminApi';
import { BuiltInRouteMeta, CustomPageItem, PageOverrideItem } from '../types';
import { sanitizeHtml } from '../utils/sanitizeHtml';
import { BANNER_COLOURS, BannerColour, buildTextBanner, readTextBanner } from '../utils/textBanner';
import { Combobox } from '../components/Combobox';
import { PageLayoutDesigner } from '../components/PageLayoutDesigner';
import { EMPTY_LAYOUT, PageLayoutConfig, parseLayoutJson, serializeLayoutJson } from '../components/pageLayoutTypes';
import { confirmDialog } from '../utils/confirmDialog';

interface PageStudioPageProps {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

export const PageStudioPage: React.FC<PageStudioPageProps> = ({ onToast }) => {
  const [appKey, setAppKey] = useState<'samsync' | 'orbit'>('samsync');
  const [routes, setRoutes] = useState<BuiltInRouteMeta[]>([]);
  const [overrides, setOverrides] = useState<Record<string, PageOverrideItem>>({});
  const [customPages, setCustomPages] = useState<CustomPageItem[]>([]);

  const [selectedRoute, setSelectedRoute] = useState('/');
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [customHtml, setCustomHtml] = useState('');
  const [bannerText, setBannerText] = useState('');
  const [bannerColour, setBannerColour] = useState<BannerColour>('info');
  // Banners written as HTML before the simple editor existed open in HTML mode so nothing is lost
  const [htmlMode, setHtmlMode] = useState(false);
  const [overrideLayout, setOverrideLayout] = useState<PageLayoutConfig>(() => ({ ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] }));
  const bannerHtml = htmlMode ? sanitizeHtml(customHtml) : buildTextBanner(bannerText, bannerColour);

  const [customSlug, setCustomSlug] = useState('');
  const [customTitle, setCustomTitle] = useState('');
  const [customDesc, setCustomDesc] = useState('');
  const [customHtmlContent, setCustomHtmlContent] = useState('');
  const [customLayout, setCustomLayout] = useState<PageLayoutConfig>(() => ({ ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] }));
  const [selectedCustomSlug, setSelectedCustomSlug] = useState<string | null>(null);

  const showRoute = useCallback(
    (routePath: string, routeList: BuiltInRouteMeta[], overrideMap: Record<string, PageOverrideItem>) => {
      setSelectedRoute(routePath);
      const meta = routeList.find((r) => r.routePath === routePath);
      const ov = overrideMap[routePath];
      setTitle(ov?.title || meta?.defaultTitle || '');
      setDescription(ov?.description || meta?.defaultDescription || '');
      const html = ov?.customHtml || '';
      const simple = readTextBanner(html);
      setCustomHtml(html);
      setHtmlMode(simple === null);
      setBannerText(simple?.text ?? '');
      setBannerColour(simple?.colour ?? 'info');
      setOverrideLayout(parseLayoutJson(ov?.layoutJson));
    },
    []
  );
  const selectRoute = (routePath: string) => showRoute(routePath, routes, overrides);

  const loadApp = useCallback(
    (targetApp: 'samsync' | 'orbit', keepRoute?: string) =>
      adminApi
        .get<{
          appKey: 'samsync' | 'orbit';
          builtInRoutes: BuiltInRouteMeta[];
          overrides: Record<string, PageOverrideItem>;
          customPages: CustomPageItem[];
        }>(`/api/pages?app=${targetApp}`)
        .then((res) => {
          setRoutes(res.builtInRoutes);
          setOverrides(res.overrides);
          setCustomPages(res.customPages);

          const routeToSelect = keepRoute && res.builtInRoutes.some((r) => r.routePath === keepRoute)
            ? keepRoute
            : (res.builtInRoutes[0]?.routePath ?? '/');
          showRoute(routeToSelect, res.builtInRoutes, res.overrides);
        })
        .catch((err) => onToast(err instanceof ApiError ? err.message : 'Failed to load pages.', 'error')),
    [onToast, showRoute]
  );

  useEffect(() => {
    void loadApp(appKey);
  }, [appKey, loadApp]);

  const handleSaveOverride = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      await adminApi.put('/api/pages/overrides', {
        appKey,
        routePath: selectedRoute,
        title,
        description,
        customHtml: bannerHtml,
        layoutJson: serializeLayoutJson(overrideLayout),
      });
      onToast(`Saved ${appKey.toUpperCase()} override for ${selectedRoute}`);
      await loadApp(appKey, selectedRoute);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Save failed.', 'error');
    }
  };

  const handleResetOverride = async () => {
    if (!(await confirmDialog({ title: `Reset ${appKey.toUpperCase()} route "${selectedRoute}" to defaults?`, confirmLabel: 'Reset' }))) return;
    try {
      await adminApi.del(`/api/pages/overrides?appKey=${appKey}&routePath=${encodeURIComponent(selectedRoute)}`);
      onToast(`Reset ${selectedRoute} to defaults`);
      await loadApp(appKey, selectedRoute);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Reset failed (may already be default).', 'error');
    }
  };

  const handleSaveCustom = async (e: React.FormEvent) => {
    e.preventDefault();
    const cleanSlug = customSlug.trim().toLowerCase().replace(/[^a-z0-9-]+/g, '-').replace(/^-|-$/g, '');
    if (!cleanSlug || !customTitle.trim()) return;
    try {
      await adminApi.post('/api/pages/custom', {
        appKey,
        slug: cleanSlug,
        title: customTitle.trim(),
        description: customDesc.trim(),
        htmlContent: sanitizeHtml(customHtmlContent),
        layoutJson: serializeLayoutJson(customLayout),
      });
      onToast(`Saved custom page "${cleanSlug}" for ${appKey.toUpperCase()}`);
      setSelectedCustomSlug(cleanSlug);
      await loadApp(appKey, selectedRoute);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to save custom page.', 'error');
    }
  };

  const handleDeleteCustom = async (slug: string) => {
    if (!(await confirmDialog({ title: `Delete custom page "/custom/${slug}" from ${appKey.toUpperCase()}?`, confirmLabel: 'Delete' }))) return;
    try {
      await adminApi.del(`/api/pages/custom/${appKey}/${encodeURIComponent(slug)}`);
      onToast(`Deleted "/custom/${slug}"`);
      if (selectedCustomSlug === slug) {
        setSelectedCustomSlug(null);
        setCustomSlug('');
        setCustomTitle('');
        setCustomDesc('');
        setCustomHtmlContent('');
        setCustomLayout({ ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] });
      }
      await loadApp(appKey, selectedRoute);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete failed.', 'error');
    }
  };

  return (
    <div>
      <div className="page-header">
        <div>
          <h1>Page Studio</h1>
          <p>Add banners, change page titles and create custom pages for Sync and ORBIT.</p>
        </div>
        <div style={{ display: 'flex', gap: 6 }}>
          <button
            type="button"
            className={`btn ${appKey === 'samsync' ? 'btn-primary' : ''}`}
            onClick={() => setAppKey('samsync')}
          >
            Sync
          </button>
          <button
            type="button"
            className={`btn ${appKey === 'orbit' ? 'btn-primary' : ''}`}
            onClick={() => setAppKey('orbit')}
          >
            ORBIT
          </button>
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(min(380px, 100%), 1fr))', gap: 16 }}>
        <div className="card">
          <div className="card-header">
            <h2 className="card-title"><Code2 size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />Built-in Route Overrides</h2>
          </div>
          <form onSubmit={(e) => void handleSaveOverride(e)} style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
            <div className="field">
              <label>Target Route</label>
              <Combobox aria-label="Target Route" value={selectedRoute} onChange={(e) => selectRoute(e.target.value)}>
                {routes.length === 0 && <option value={selectedRoute}>Loading pages...</option>}
                {routes.map((r) => (
                  <option key={r.routePath} value={r.routePath}>
                    {r.routePath} — {r.defaultTitle} {overrides[r.routePath] ? '(Customized)' : ''}
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="field">
              <label>Page Title</label>
              <input aria-label="Page Title" type="text" value={title} onChange={(e) => setTitle(e.target.value)} />
            </div>
            <div className="field">
              <label>Page Description</label>
              <input aria-label="Page Description" type="text" value={description} onChange={(e) => setDescription(e.target.value)} />
            </div>
            {htmlMode ? (
              <div className="field">
                <label>Banner HTML (unsafe parts are removed when saved)</label>
                <textarea aria-label="Banner HTML"
                  rows={5}
                  className="mono"
                  value={customHtml}
                  onChange={(e) => setCustomHtml(e.target.value)}
                  placeholder="<div style='...'>Notice banner...</div>"
                />
              </div>
            ) : (
              <div className="form-grid">
                <div className="field">
                  <label>Banner text</label>
                  <input aria-label="Banner text" type="text" value={bannerText} onChange={(e) => setBannerText(e.target.value)} placeholder="Leave empty for no banner" />
                </div>
                <div className="field">
                  <label>Banner colour</label>
                  <Combobox aria-label="Banner colour" value={bannerColour} onChange={(e) => setBannerColour(e.target.value as BannerColour)}>
                    {Object.entries(BANNER_COLOURS).map(([key, c]) => (
                      <option key={key} value={key}>{c.label}</option>
                    ))}
                  </Combobox>
                </div>
              </div>
            )}
            <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
              <input
                type="checkbox"
                checked={htmlMode}
                onChange={async (e) => {
                  if (e.target.checked) {
                    setCustomHtml(buildTextBanner(bannerText, bannerColour));
                    setHtmlMode(true);
                    return;
                  }
                  const simple = readTextBanner(sanitizeHtml(customHtml));
                  if (!simple && !(await confirmDialog({ title: 'Replace it with a plain text banner?', message: 'This HTML is more than plain text.', confirmLabel: 'Replace' }))) return;
                  setBannerText(simple?.text ?? '');
                  setBannerColour(simple?.colour ?? 'info');
                  setHtmlMode(false);
                }}
              />
              Edit the banner as HTML
            </label>
            {bannerHtml && (
              <div>
                <div style={{ fontSize: 11.5, color: 'var(--muted)', marginBottom: 4 }}>Preview</div>
                <div
                  style={{ padding: 10, border: '1px dashed var(--border-strong)', borderRadius: 8 }}
                  dangerouslySetInnerHTML={{ __html: bannerHtml }}
                />
              </div>
            )}
            <PageLayoutDesigner
              value={overrideLayout}
              onChange={setOverrideLayout}
              routePath={selectedRoute}
            />
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
              {overrides[selectedRoute] && (
                <button type="button" className="btn" onClick={() => void handleResetOverride()}>
                  <RotateCcw size={13} />
                  <span>Reset</span>
                </button>
              )}
              <button type="submit" className="btn btn-primary">
                <Save size={13} />
                <span>Save Override</span>
              </button>
            </div>
          </form>
        </div>

        <div className="card">
          <div className="card-header">
            <h2 className="card-title">Custom Pages ({customPages.length})</h2>
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => {
                setSelectedCustomSlug(null);
                setCustomSlug('');
                setCustomTitle('');
                setCustomDesc('');
                setCustomHtmlContent('');
                setCustomLayout({ ...EMPTY_LAYOUT, hiddenSections: [], sectionOrder: [], widgets: [] });
              }}
            >
              <Plus size={13} />
              <span>New</span>
            </button>
          </div>

          {customPages.length > 0 && (
            <div className="table-wrap" style={{ marginBottom: 14 }}>
              <table>
                <thead>
                  <tr>
                    <th>Slug</th>
                    <th>Title</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {customPages.map((cp) => (
                    <tr key={cp.slug}>
                      <td className="mono">/custom/{cp.slug}</td>
                      <td>{cp.title}</td>
                      <td>
                        <div style={{ display: 'flex', gap: 6 }}>
                          <button
                            type="button"
                            className="btn btn-sm"
                            onClick={() => {
                              setSelectedCustomSlug(cp.slug);
                              setCustomSlug(cp.slug);
                              setCustomTitle(cp.title);
                              setCustomDesc(cp.description);
                              setCustomHtmlContent(cp.htmlContent);
                              setCustomLayout(parseLayoutJson(cp.layoutJson));
                            }}
                          >
                            Edit
                          </button>
                          <button aria-label={`Delete ${cp.title}`} type="button" className="btn btn-sm btn-danger" onClick={() => void handleDeleteCustom(cp.slug)}>
                            <Trash2 size={13} />
                          </button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          <form onSubmit={(e) => void handleSaveCustom(e)} style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
            <div className="form-grid">
              <div className="field">
                <label>Slug</label>
                <input aria-label="Slug"
                  type="text"
                  required
                  value={customSlug}
                  onChange={(e) => setCustomSlug(e.target.value)}
                  placeholder="runbook-links"
                  disabled={selectedCustomSlug !== null}
                />
              </div>
              <div className="field">
                <label>Title</label>
                <input aria-label="Title" type="text" required value={customTitle} onChange={(e) => setCustomTitle(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label>Description</label>
              <input aria-label="Description" type="text" value={customDesc} onChange={(e) => setCustomDesc(e.target.value)} />
            </div>
            <div className="field">
              <label>HTML Content</label>
              <textarea aria-label="HTML Content" rows={5} className="mono" value={customHtmlContent} onChange={(e) => setCustomHtmlContent(e.target.value)} />
            </div>
            <PageLayoutDesigner value={customLayout} onChange={setCustomLayout} />
            <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
              <button type="submit" className="btn btn-primary">
                <Save size={13} />
                <span>{selectedCustomSlug ? 'Update Custom Page' : 'Create Custom Page'}</span>
              </button>
            </div>
          </form>
        </div>
      </div>
    </div>
  );
};
