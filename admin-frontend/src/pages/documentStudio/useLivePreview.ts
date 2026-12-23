import { useCallback, useEffect, useState } from 'react';
import { adminApi, ApiError } from '../../api/adminApi';
import { DocumentPreviewResponse, DocumentTemplateSchema, DocumentTocEntry } from '../../types';
import { triggerBlobDownload } from './studioModel';

type Toast = (msg: string, kind?: 'info' | 'error') => void;

interface LivePreviewInput {
  templateId: string;
  templateKey: string;
  schema: DocumentTemplateSchema;
  themeId: string;
  targetApp: string;
  /** Only re-render while the Templates tab is open. */
  enabled: boolean;
  onToast: Toast;
}

/** Live A4 preview of the draft (debounced on schema/theme/account change) and the Test PDF download. */
export function useLivePreview({ templateId, templateKey, schema, themeId, targetApp, enabled, onToast }: LivePreviewInput) {
  const [previewAccountId, setPreviewAccountId] = useState<string>('');
  const [previewHtml, setPreviewHtml] = useState<string>('');
  const [previewToc, setPreviewToc] = useState<DocumentTocEntry[]>([]);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [pdfDownloading, setPdfDownloading] = useState(false);

  const runPreview = useCallback(async () => {
    if (!templateId) return;
    setPreviewLoading(true);
    try {
      const res = await adminApi.post<DocumentPreviewResponse>(
        `/api/document-studio/templates/${templateId}/preview`,
        {
          schema,
          themeId: themeId || null,
          accountId: previewAccountId || null,
          sourceApp: targetApp === 'orbit' ? 'orbit' : 'samsync',
        }
      );
      setPreviewHtml(res.combinedPreviewHtml);
      setPreviewToc(res.tocEntries ?? []);
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Preview render failed.', 'error');
    } finally {
      setPreviewLoading(false);
    }
  }, [templateId, schema, themeId, previewAccountId, targetApp, onToast]);

  useEffect(() => {
    if (!templateId || !enabled) return;
    const handle = window.setTimeout(() => {
      void runPreview();
    }, 350);
    return () => window.clearTimeout(handle);
  }, [templateId, schema, themeId, previewAccountId, enabled, runPreview]);

  const handleDownloadTestPdf = async () => {
    if (!templateId) return;
    setPdfDownloading(true);
    try {
      const blob = await adminApi.postBlob(
        `/api/document-studio/templates/${templateId}/test-pdf`,
        {
          schema,
          themeId: themeId || null,
          accountId: previewAccountId || null,
          sourceApp: targetApp === 'orbit' ? 'orbit' : 'samsync',
        }
      );
      triggerBlobDownload(blob, `${templateKey || 'template'}-test.pdf`);
      onToast('Downloaded Test PDF');
    } catch (err) {
      onToast(err instanceof ApiError ? err.message : 'Test PDF export failed.', 'error');
    } finally {
      setPdfDownloading(false);
    }
  };

  return {
    previewAccountId,
    setPreviewAccountId,
    previewHtml,
    previewToc,
    previewLoading,
    pdfDownloading,
    runPreview,
    handleDownloadTestPdf,
  };
}

export type LivePreview = ReturnType<typeof useLivePreview>;
