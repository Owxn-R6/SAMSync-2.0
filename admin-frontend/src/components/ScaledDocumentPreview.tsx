import React, { useEffect, useRef, useState } from 'react';

interface ScaledDocumentPreviewProps {
  html: string;
  pageSize?: string;
  orientation?: string;
  title?: string;
}

type ZoomMode = 'fit' | 0.75 | 1;

export const ScaledDocumentPreview: React.FC<ScaledDocumentPreviewProps> = ({
  html,
  pageSize = 'A4',
  orientation = 'Portrait',
  title = 'Live A4 Document Preview',
}) => {
  const wrapRef = useRef<HTMLDivElement | null>(null);
  const [wrapSize, setWrapSize] = useState<{ width: number; height: number }>({
    width: 0,
    height: 640,
  });
  const [zoomMode, setZoomMode] = useState<ZoomMode>('fit');

  const isLandscape = orientation.trim().toLowerCase() === 'landscape';
  const isLetter = pageSize.trim().toLowerCase() === 'letter';
  // Native pixel width covering 210mm/297mm/Letter sheet + 32px preview-body padding + scrollbar allowance
  const docWidthPx = isLandscape ? (isLetter ? 1104 : 1176) : isLetter ? 868 : 848;

  useEffect(() => {
    const el = wrapRef.current;
    if (!el || typeof ResizeObserver === 'undefined') return;

    const update = () => {
      setWrapSize({
        width: el.clientWidth,
        height: el.clientHeight,
      });
    };

    update();
    const ro = new ResizeObserver(update);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  const availableWidth = Math.max(0, wrapSize.width - 12);
  const fitScale =
    availableWidth > 0 ? Math.min(1, Math.max(0.25, availableWidth / docWidthPx)) : 0.65;
  const scale = zoomMode === 'fit' ? fitScale : zoomMode;
  const stageHeight = Math.max(520, wrapSize.height - 12);
  const iframeHeight = Math.ceil(stageHeight / scale);

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
      <div className="doc-preview-zoombar">
        <span style={{ fontSize: 11.5, color: 'var(--muted)' }}>
          {pageSize} {orientation} · {Math.round(scale * 100)}%
        </span>
        <div style={{ display: 'flex', gap: 6 }}>
          <button
            type="button"
            className={`btn btn-sm ${zoomMode === 'fit' ? 'btn-primary' : ''}`}
            onClick={() => setZoomMode('fit')}
          >
            Fit ({Math.round(fitScale * 100)}%)
          </button>
          <button
            type="button"
            className={`btn btn-sm ${zoomMode === 0.75 ? 'btn-primary' : ''}`}
            onClick={() => setZoomMode(0.75)}
          >
            75%
          </button>
          <button
            type="button"
            className={`btn btn-sm ${zoomMode === 1 ? 'btn-primary' : ''}`}
            onClick={() => setZoomMode(1)}
          >
            100%
          </button>
        </div>
      </div>

      <div
        ref={wrapRef}
        className="doc-preview-frame-wrap"
        style={{ overflow: zoomMode === 'fit' ? 'hidden' : 'auto' }}
      >
        <div
          className="doc-preview-stage"
          style={{
            width: Math.floor(docWidthPx * scale),
            height: Math.floor(stageHeight),
          }}
        >
          <iframe
            title={title}
            sandbox=""
            srcDoc={html}
            style={{
              width: docWidthPx,
              height: iframeHeight,
              transform: `scale(${scale})`,
              transformOrigin: 'top left',
              border: 'none',
              display: 'block',
              background: '#ffffff',
            }}
          />
        </div>
      </div>
    </div>
  );
};
