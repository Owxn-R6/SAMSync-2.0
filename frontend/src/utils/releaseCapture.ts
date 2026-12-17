// The docs.flexera.com "Sync to SAMSync" button (a bookmarklet).
// docs.flexera.com blocks automated readers, so a person opens a release notes page in their own browser and presses
// the button. It opens SAMSync's /releases/capture page and hands it the page with postMessage. Both sides check
// the other's origin, and SAMSync.Api checks the page again (ReleaseCapture.cs) before reading or saving it.

export const FLEXERA_DOCS_ORIGIN = 'https://docs.flexera.com';
export const CAPTURE_PATH = '/releases/capture';
export const READY_TYPE = 'samsync-release-capture-ready';
export const CAPTURE_TYPE = 'samsync-release-capture';
/** KEEP IN STEP with ReleaseCapture.MaxHtmlChars in backend/SamSync.Api/Data/ReleaseCapture.cs */
export const MAX_HTML_CHARS = 3_000_000;

export interface CapturedPage {
  url: string;
  html: string;
}

/** The bookmarklet's code for this SAMSync site. Only https origins (or localhost for development) are allowed. */
export function buildBookmarklet(samsyncOrigin: string): string {
  const origin = new URL(samsyncOrigin).origin;
  const o = JSON.stringify(origin);
  const docsHost = JSON.stringify(new URL(FLEXERA_DOCS_ORIGIN).hostname);
  return (
    'javascript:(()=>{' +
    `var o=${o};` +
    `if(location.hostname!==${docsHost}){alert('Open a product release notes page on docs.flexera.com, then press Sync to SAMSync.');return}` +
    "var m=document.querySelector('main')||document.querySelector('article');" +
    "if(!m){alert('This page has no release notes to sync.');return}" +
    "var t=document.createElement('title');t.textContent=document.title;" +
    "var h='<html><head>'+t.outerHTML+'</head><body>'+m.outerHTML+'</body></html>';" +
    `var w=window.open(o+${JSON.stringify(CAPTURE_PATH)},'samsync-release-capture');` +
    "if(!w){alert('Allow pop-ups on docs.flexera.com so the page can open in SAMSync.');return}" +
    'function f(e){' +
    `if(e.origin!==o||e.source!==w||!e.data||e.data.type!==${JSON.stringify(READY_TYPE)})return;` +
    "window.removeEventListener('message',f);" +
    `w.postMessage({type:${JSON.stringify(CAPTURE_TYPE)},url:location.href,html:h},o)}` +
    "window.addEventListener('message',f)})();"
  );
}

/**
 * The page the button sent, or null when the message isn't one: it must come from docs.flexera.com, from the window
 * that opened this one, and hold a page address and its HTML.
 */
export function readCaptureMessage(
  event: Pick<MessageEvent, 'origin' | 'source' | 'data'>,
  opener: unknown
): CapturedPage | null {
  if (event.origin !== FLEXERA_DOCS_ORIGIN) return null;
  if (!opener || event.source !== opener) return null;
  const data = event.data as { type?: unknown; url?: unknown; html?: unknown } | null;
  if (!data || typeof data !== 'object' || data.type !== CAPTURE_TYPE) return null;
  if (typeof data.url !== 'string' || typeof data.html !== 'string') return null;
  if (data.html.length === 0 || data.html.length > MAX_HTML_CHARS) return null;
  let url: URL;
  try {
    url = new URL(data.url);
  } catch {
    return null;
  }
  if (url.origin !== FLEXERA_DOCS_ORIGIN) return null;
  return { url: data.url, html: data.html };
}
