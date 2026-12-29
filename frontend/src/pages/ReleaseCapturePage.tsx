import React, { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { ArrowLeft, Save } from 'lucide-react';
import { apiJson } from '../api/client';
import { useRole } from '../auth/RoleContext';
import { useToast } from '../context/ToastContext';
import { CapturedReleasePage } from '../types';
import {
  buildBookmarklet,
  CapturedPage,
  FLEXERA_DOCS_ORIGIN,
  READY_TYPE,
  readCaptureMessage,
} from '../utils/releaseCapture';
import { formatDate } from '../utils/localDate';

// /releases/capture: where the docs.flexera.com "Sync to SAMSync" button sends a release notes page.
// Opened by the button, it tells docs.flexera.com it's ready, takes the page, shows the versions SAMSync found and
// saves them when the person presses Save. Opened directly, it explains how to add the button.
export const ReleaseCapturePage: React.FC = () => {
  const { role, can } = useRole();
  const { showToast } = useToast();
  const linkRef = useRef<HTMLAnchorElement>(null);
  const [page, setPage] = useState<CapturedPage | null>(null);
  const [preview, setPreview] = useState<CapturedReleasePage | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);
  const openedByButton = typeof window !== 'undefined' && !!window.opener;

  // React won't render a javascript: link, so set it on the element itself.
  useEffect(() => {
    linkRef.current?.setAttribute('href', buildBookmarklet(window.location.origin));
  }, []);

  useEffect(() => {
    const opener = window.opener as Window | null;
    if (!opener) return;
    const onMessage = (event: MessageEvent) => {
      const got = readCaptureMessage(event, opener);
      if (!got) return;
      setBusy(true);
      setError(null);
      setPage(got);
    };
    window.addEventListener('message', onMessage);
    try {
      opener.postMessage({ type: READY_TYPE }, FLEXERA_DOCS_ORIGIN);
    } catch {
      // The opener went away; the instructions below still show.
    }
    return () => window.removeEventListener('message', onMessage);
  }, []);

  useEffect(() => {
    if (!page) return;
    let live = true;
    apiJson<CapturedReleasePage>('/vendor-releases/capture', role, {
      method: 'POST',
      body: { url: page.url, html: page.html, save: false },
      timeoutMs: 30000,
    })
      .then((p) => live && setPreview(p))
      .catch((e: Error) => live && setError(e.message))
      .finally(() => live && setBusy(false));
    return () => {
      live = false;
    };
  }, [page, role]);

  const handleSave = async () => {
    if (!page) return;
    setBusy(true);
    setError(null);
    try {
      const p = await apiJson<CapturedReleasePage>('/vendor-releases/capture', role, {
        method: 'POST',
        body: { url: page.url, html: page.html, save: true },
        timeoutMs: 30000,
      });
      setPreview(p);
      setSaved(true);
      showToast(`Saved ${p.productName} release notes`);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const newest = preview?.releases[0];

  return (
    <div>
      <div className="record-command-bar">
        <div className="breadcrumb-row">
          <Link className="breadcrumb-link" to="/">
            <ArrowLeft size={15} /> Home
          </Link>
          <span style={{ color: 'var(--muted)' }}>/</span>
          <h1 style={{ fontSize: 15, margin: 0 }}>Sync release notes</h1>
          {saved && <span className="badge badge-green">Saved</span>}
        </div>
        {preview && (
          <button
            className="btn btn-primary"
            disabled={busy || saved || !can('releases:write') || preview.releases.length === 0}
            onClick={() => void handleSave()}
            title={can('releases:write') ? undefined : 'Your role can view release versions but not sync them'}
          >
            <Save size={14} /> Save
          </button>
        )}
      </div>

      {(page || openedByButton) && (
        <div className="card" data-testid="release-capture-result">
          <div className="card-header">
            <h3>{preview ? preview.title || preview.productName : 'Waiting for the page from docs.flexera.com…'}</h3>
          </div>
          <div className="card-body">
            {error && <p className="badge badge-red" role="alert">{error}</p>}
            {busy && !preview && <p>Reading the page…</p>}
            {preview && (
              <>
                <p style={{ marginTop: 0 }}>
                  {preview.productName}: {preview.releases.length === 0
                    ? 'no versions with a release date were found on this page, so it can’t be saved.'
                    : `${preview.releases.length} release(s) found, newest ${newest?.version} (${formatDate(newest?.releaseDate)}).`}{' '}
                  {saved ? 'Saved. Home now shows it.' : 'Press Save to update Sync.'}
                </p>
                {preview.releases.length > 0 && (
                  <div className="table-wrap">
                    <table className="data-table">
                      <thead>
                        <tr>
                          <th>Version</th>
                          <th>Release date</th>
                        </tr>
                      </thead>
                      <tbody>
                        {preview.releases.map((r) => (
                          <tr key={r.version}>
                            <td className="mono-id">{r.version}</td>
                            <td className="mono-id">{formatDate(r.releaseDate)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </>
            )}
          </div>
        </div>
      )}

      <div className="card">
        <div className="card-header">
          <h3>Add the Sync button to your browser</h3>
        </div>
        <div className="card-body">
          <ol style={{ marginTop: 0, paddingLeft: 18, lineHeight: 1.7 }}>
            <li>
              Drag this button to your bookmarks bar:{' '}
              <a ref={linkRef} className="btn" data-testid="release-bookmarklet" onClick={(e) => e.preventDefault()}>
                Send to Sync
              </a>
            </li>
            <li>Open a product&apos;s release notes page on docs.flexera.com in this browser.</li>
            <li>Press Send to Sync in your bookmarks bar. This page opens with the versions it found; press Save.</li>
          </ol>
          <p className="triage-item-meta" style={{ margin: 0 }}>
            The button only sends the page you&apos;re looking at, and only to this Sync site. Each page covers one product
            and major version, so sync the page for the newest major version of each product you want on Home.
          </p>
        </div>
      </div>
    </div>
  );
};
