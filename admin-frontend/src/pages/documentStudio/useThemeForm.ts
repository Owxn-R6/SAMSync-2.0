import React, { useCallback, useState } from 'react';
import { adminApi, ApiError } from '../../api/adminApi';
import { DocumentThemeItem } from '../../types';
import { confirmDialog } from '../../utils/confirmDialog';

type Toast = (msg: string, kind?: 'info' | 'error') => void;

/** Brand theme editor form: load a theme, start a new one, save and archive. */
export function useThemeForm(
  themes: DocumentThemeItem[],
  setThemes: React.Dispatch<React.SetStateAction<DocumentThemeItem[]>>,
  onToast: Toast
) {
  const [selectedThemeId, setSelectedThemeId] = useState<string>('');
  const [themeSlug, setThemeSlug] = useState('');
  const [themeName, setThemeName] = useState('');
  const [themeDesc, setThemeDesc] = useState('');
  const [themePrimary, setThemePrimary] = useState('#6b3f6b');
  const [themeSecondary, setThemeSecondary] = useState('#4a254a');
  const [themeAccent, setThemeAccent] = useState('#8b5a8b');
  const [themeText, setThemeText] = useState('#1f2937');
  const [themeMuted, setThemeMuted] = useState('#555555');
  const [themeFont, setThemeFont] = useState('"Avenir Next LT Pro", "Segoe UI", Arial, sans-serif');
  const [themeLogoId, setThemeLogoId] = useState<string>('');
  const [themeBgId, setThemeBgId] = useState<string>('');
  const [themeHeaderHtml, setThemeHeaderHtml] = useState('');
  const [themeFooterHtml, setThemeFooterHtml] = useState('');
  const [themeCustomCss, setThemeCustomCss] = useState('');
  const [themeIsDefault, setThemeIsDefault] = useState(false);

  const loadThemeIntoForm = useCallback((t: DocumentThemeItem) => {
    setSelectedThemeId(t.id);
    setThemeSlug(t.slug);
    setThemeName(t.name);
    setThemeDesc(t.description);
    setThemePrimary(t.primaryColor);
    setThemeSecondary(t.secondaryColor);
    setThemeAccent(t.accentColor);
    setThemeText(t.textColor);
    setThemeMuted(t.mutedColor);
    setThemeFont(t.fontFamily);
    setThemeLogoId(t.headerLogoAssetId ?? '');
    setThemeBgId(t.coverBackgroundAssetId ?? '');
    setThemeHeaderHtml(t.headerHtml ?? '');
    setThemeFooterHtml(t.footerHtml ?? '');
    setThemeCustomCss(t.customCss ?? '');
    setThemeIsDefault(t.isDefault);
  }, []);

  const handleNewTheme = () => {
    setSelectedThemeId('');
    setThemeSlug('');
    setThemeName('');
    setThemeDesc('');
    setThemePrimary('#6b3f6b');
    setThemeSecondary('#4a254a');
    setThemeAccent('#8b5a8b');
    setThemeText('#1f2937');
    setThemeMuted('#555555');
    setThemeFont('"Avenir Next LT Pro", "Segoe UI", Arial, sans-serif');
    setThemeLogoId('');
    setThemeBgId('');
    setThemeHeaderHtml('');
    setThemeFooterHtml('');
    setThemeCustomCss('');
    setThemeIsDefault(false);
  };

  const handleSaveTheme = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!themeName.trim()) return;
    const payload = {
      slug: themeSlug.trim() || undefined,
      name: themeName.trim(),
      description: themeDesc.trim(),
      primaryColor: themePrimary,
      secondaryColor: themeSecondary,
      accentColor: themeAccent,
      textColor: themeText,
      mutedColor: themeMuted,
      fontFamily: themeFont.trim(),
      headerLogoAssetId: themeLogoId || null,
      coverBackgroundAssetId: themeBgId || null,
      headerHtml: themeHeaderHtml,
      footerHtml: themeFooterHtml,
      customCss: themeCustomCss,
      isDefault: themeIsDefault,
      isActive: true,
    };

    try {
      if (selectedThemeId) {
        const updated = await adminApi.put<DocumentThemeItem>(
          `/api/document-studio/themes/${selectedThemeId}`,
          payload
        );
        const refreshed = await adminApi.get<{ themes: DocumentThemeItem[] }>('/api/document-studio/themes');
        setThemes(refreshed.themes);
        loadThemeIntoForm(updated);
        onToast(`Saved theme "${updated.name}"`);
      } else {
        const created = await adminApi.post<DocumentThemeItem>('/api/document-studio/themes', payload);
        const refreshed = await adminApi.get<{ themes: DocumentThemeItem[] }>('/api/document-studio/themes');
        setThemes(refreshed.themes);
        loadThemeIntoForm(created);
        onToast(`Created theme "${created.name}"`);
      }
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Failed to save theme.', 'error');
    }
  };

  const handleDeleteTheme = async (t: DocumentThemeItem) => {
    if (!(await confirmDialog({ title: `Archive theme "${t.name}"?`, confirmLabel: 'Archive' }))) return;
    try {
      await adminApi.del(`/api/document-studio/themes/${t.id}`);
      const next = themes.filter((x) => x.id !== t.id);
      setThemes(next);
      if (selectedThemeId === t.id && next.length > 0) {
        loadThemeIntoForm(next[0]);
      }
      onToast(`Archived theme "${t.name}"`);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Delete theme failed.', 'error');
    }
  };

  return {
    selectedThemeId,
    themeSlug,
    setThemeSlug,
    themeName,
    setThemeName,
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
    loadThemeIntoForm,
    handleNewTheme,
    handleSaveTheme,
    handleDeleteTheme,
  };
}

export type ThemeForm = ReturnType<typeof useThemeForm>;
