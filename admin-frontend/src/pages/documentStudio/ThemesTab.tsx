import React from 'react';
import { Image as ImageIcon, Palette, Plus, Save, Trash2, Upload } from 'lucide-react';
import { DocumentAssetItem, DocumentThemeItem } from '../../types';
import { formatBytes } from './studioModel';
import { AssetUpload } from './useAssetUpload';
import { ThemeForm } from './useThemeForm';
import { Combobox } from '../../components/Combobox';

interface ThemesTabProps {
  themeForm: ThemeForm;
  assetUpload: AssetUpload;
  themes: DocumentThemeItem[];
  assets: DocumentAssetItem[];
}

/** Brand theme editor and raster asset uploader/library. */
export const ThemesTab: React.FC<ThemesTabProps> = ({ themeForm, assetUpload, themes, assets }) => {
  const {
    selectedThemeId,
    loadThemeIntoForm,
    handleNewTheme,
    handleSaveTheme,
    handleDeleteTheme,
    themeName,
    setThemeName,
    themeSlug,
    setThemeSlug,
    themeDesc,
    setThemeDesc,
    themePrimary,
    setThemePrimary,
    themeSecondary,
    setThemeSecondary,
    themeAccent,
    setThemeAccent,
    themeText,
    setThemeText,
    themeMuted,
    setThemeMuted,
    themeFont,
    setThemeFont,
    themeLogoId,
    setThemeLogoId,
    themeBgId,
    setThemeBgId,
    themeHeaderHtml,
    setThemeHeaderHtml,
    themeFooterHtml,
    setThemeFooterHtml,
    themeCustomCss,
    setThemeCustomCss,
    themeIsDefault,
    setThemeIsDefault,
  } = themeForm;
  const {
    assetFile,
    assetName,
    setAssetName,
    assetKey,
    setAssetKey,
    assetError,
    uploadingAsset,
    fileInputRef,
    handleAssetFileSelected,
    handleUploadAsset,
    handleDeleteAsset,
  } = assetUpload;
  return (
    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(min(420px, 100%), 1fr))', gap: 16 }}>
      {/* Brand Themes Editor */}
      <div className="card">
        <div className="card-header">
          <h2 className="card-title">
            <Palette size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
            Brand Themes ({themes.length})
          </h2>
          <button type="button" className="btn btn-sm" onClick={handleNewTheme}>
            <Plus size={13} />
            <span>New Theme</span>
          </button>
        </div>

        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginBottom: 14 }}>
          {themes.map((t) => (
            <button
              key={t.id}
              type="button"
              className={`btn btn-sm ${selectedThemeId === t.id ? 'btn-primary' : ''}`}
              onClick={() => loadThemeIntoForm(t)}
            >
              <span
                style={{
                  width: 10,
                  height: 10,
                  borderRadius: '50%',
                  background: t.primaryColor,
                  border: '1px solid rgba(255,255,255,0.4)',
                }}
              />
              <span>{t.name}</span>
              {t.isDefault && <span className="pill pill-green">Default</span>}
            </button>
          ))}
        </div>

        <form onSubmit={(e) => void handleSaveTheme(e)} style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          <div className="form-grid">
            <div className="field">
              <label>Theme Name</label>
              <input aria-label="Theme Name" type="text" required value={themeName} onChange={(e) => setThemeName(e.target.value)} />
            </div>
            <div className="field">
              <label>Slug</label>
              <input aria-label="Slug" type="text" className="mono" value={themeSlug} onChange={(e) => setThemeSlug(e.target.value)} />
            </div>
          </div>
          <div className="field">
            <label>Description</label>
            <input aria-label="Description" type="text" value={themeDesc} onChange={(e) => setThemeDesc(e.target.value)} />
          </div>

          <div className="form-grid">
            <div className="field">
              <label>Primary Color</label>
              <div className="doc-color-swatch">
                <input aria-label="Primary Color" type="color" value={themePrimary} onChange={(e) => setThemePrimary(e.target.value)} />
                <input aria-label="Primary Color (value)" type="text" className="mono" value={themePrimary} onChange={(e) => setThemePrimary(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label>Secondary Color</label>
              <div className="doc-color-swatch">
                <input aria-label="Secondary Color" type="color" value={themeSecondary} onChange={(e) => setThemeSecondary(e.target.value)} />
                <input aria-label="Secondary Color (value)" type="text" className="mono" value={themeSecondary} onChange={(e) => setThemeSecondary(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label>Accent Color</label>
              <div className="doc-color-swatch">
                <input aria-label="Accent Color" type="color" value={themeAccent} onChange={(e) => setThemeAccent(e.target.value)} />
                <input aria-label="Accent Color (value)" type="text" className="mono" value={themeAccent} onChange={(e) => setThemeAccent(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label>Body Text Color</label>
              <div className="doc-color-swatch">
                <input aria-label="Body Text Color" type="color" value={themeText} onChange={(e) => setThemeText(e.target.value)} />
                <input aria-label="Body Text Color (value)" type="text" className="mono" value={themeText} onChange={(e) => setThemeText(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label>Muted Color</label>
              <div className="doc-color-swatch">
                <input aria-label="Muted Color" type="color" value={themeMuted} onChange={(e) => setThemeMuted(e.target.value)} />
                <input aria-label="Muted Color (value)" type="text" className="mono" value={themeMuted} onChange={(e) => setThemeMuted(e.target.value)} />
              </div>
            </div>
            <div className="field">
              <label>Font Family</label>
              <input aria-label="Font Family" type="text" value={themeFont} onChange={(e) => setThemeFont(e.target.value)} />
            </div>
          </div>

          <div className="form-grid">
            <div className="field">
              <label>Header Logo Asset</label>
              <Combobox aria-label="Header Logo Asset" value={themeLogoId} onChange={(e) => setThemeLogoId(e.target.value)}>
                <option value="">Default (softcat-logo)</option>
                {assets.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name} ({a.assetKey})
                  </option>
                ))}
              </Combobox>
            </div>
            <div className="field">
              <label>Cover Background Asset</label>
              <Combobox aria-label="Cover Background Asset" value={themeBgId} onChange={(e) => setThemeBgId(e.target.value)}>
                <option value="">Default (softcat-cover-bg)</option>
                {assets.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.name} ({a.assetKey})
                  </option>
                ))}
              </Combobox>
            </div>
          </div>

          <div className="field">
            <label>Custom Header HTML (optional override, sanitized)</label>
            <textarea aria-label="Custom Header HTML (optional override, sanitized)" rows={2} className="mono" value={themeHeaderHtml} onChange={(e) => setThemeHeaderHtml(e.target.value)} />
          </div>
          <div className="field">
            <label>Custom Footer HTML (optional override, sanitized)</label>
            <textarea aria-label="Custom Footer HTML (optional override, sanitized)" rows={2} className="mono" value={themeFooterHtml} onChange={(e) => setThemeFooterHtml(e.target.value)} />
          </div>
          <div className="field">
            <label>Custom Print CSS (sanitized)</label>
            <textarea aria-label="Custom Print CSS (sanitized)" rows={3} className="mono" value={themeCustomCss} onChange={(e) => setThemeCustomCss(e.target.value)} />
          </div>

          <label style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: 12.5 }}>
            <input
              type="checkbox"
              checked={themeIsDefault}
              onChange={(e) => setThemeIsDefault(e.target.checked)}
            />
            Set as Default Brand Theme
          </label>

          <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8 }}>
            {selectedThemeId && !themeIsDefault ? (
              <button
                type="button"
                className="btn btn-danger"
                onClick={() => {
                  const t = themes.find((x) => x.id === selectedThemeId);
                  if (t) void handleDeleteTheme(t);
                }}
              >
                <Trash2 size={13} />
                <span>Archive Theme</span>
              </button>
            ) : (
              <span />
            )}
            <button type="submit" className="btn btn-primary">
              <Save size={13} />
              <span>{selectedThemeId ? 'Update Theme' : 'Create Theme'}</span>
            </button>
          </div>
        </form>
      </div>

      {/* Raster Assets Uploader & Library */}
      <div className="card">
        <div className="card-header">
          <h2 className="card-title">
            <ImageIcon size={15} style={{ verticalAlign: 'middle', marginRight: 6 }} />
            Raster Brand Assets ({assets.length})
          </h2>
          <span className="pill pill-info">PNG / JPEG / WEBP · Max 2 MB · No SVG</span>
        </div>

        <form
          onSubmit={(e) => void handleUploadAsset(e)}
          style={{
            padding: 12,
            borderRadius: 10,
            border: '1px dashed var(--border-strong)',
            background: 'var(--surface-alt)',
            marginBottom: 14,
            display: 'flex',
            flexDirection: 'column',
            gap: 10,
          }}
        >
          <div className="form-grid">
            <div className="field">
              <label>Select Raster Image (.png, .jpg, .jpeg, .webp)</label>
              <input aria-label="Select Raster Image (.png, .jpg, .jpeg, .webp)"
                ref={fileInputRef}
                type="file"
                accept=".png,.jpg,.jpeg,.webp,image/png,image/jpeg,image/webp"
                onChange={(e) => handleAssetFileSelected(e.target.files?.[0] ?? null)}
              />
            </div>
            <div className="field">
              <label>Display Name</label>
              <input aria-label="Display Name"
                type="text"
                value={assetName}
                onChange={(e) => setAssetName(e.target.value)}
                placeholder="Customer Logo"
              />
            </div>
            <div className="field">
              <label>Asset Key (optional)</label>
              <input aria-label="Asset Key (optional)"
                type="text"
                className="mono"
                value={assetKey}
                onChange={(e) => setAssetKey(e.target.value)}
                placeholder="customer-logo"
              />
            </div>
          </div>

          {assetError && (
            <div className="banner banner-error" role="alert" style={{ marginBottom: 0 }}>
              {assetError}
            </div>
          )}

          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <span style={{ fontSize: 12, color: 'var(--muted)' }}>
              {assetFile ? `${assetFile.name} (${formatBytes(assetFile.size)})` : 'No file selected'}
            </span>
            <button type="submit" className="btn btn-primary btn-sm" disabled={uploadingAsset}>
              <Upload size={13} />
              <span>{uploadingAsset ? 'Uploading...' : 'Upload Raster Asset'}</span>
            </button>
          </div>
        </form>

        <div className="doc-asset-grid">
          {assets.map((asset) => (
            <div key={asset.id} className="doc-asset-card">
              <div className="doc-asset-thumb">
                <img src={asset.rawUrl} alt={asset.name} />
              </div>
              <div style={{ padding: 10, display: 'flex', flexDirection: 'column', gap: 4 }}>
                <strong style={{ fontSize: 13 }}>{asset.name}</strong>
                <div className="mono" style={{ fontSize: 11, color: 'var(--info-fg)' }}>
                  {asset.assetKey}
                </div>
                <div style={{ fontSize: 11.5, color: 'var(--muted)' }}>
                  {asset.contentType} · {formatBytes(asset.sizeBytes)}
                  {asset.widthPx && asset.heightPx ? ` · ${asset.widthPx}×${asset.heightPx}` : ''}
                </div>
                <div className="mono" style={{ fontSize: 10.5, color: 'var(--muted)' }}>
                  SHA256: {asset.sha256.slice(0, 14)}…
                </div>
                <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 4 }}>
                  <button
                    type="button"
                    className="btn btn-sm btn-danger"
                    onClick={() => void handleDeleteAsset(asset)}
                  >
                    <Trash2 size={12} />
                    <span>Archive</span>
                  </button>
                </div>
              </div>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
};
