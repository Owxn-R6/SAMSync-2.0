// Only what is listed here gets through. Anything else is dropped, so a new browser feature is blocked until it is added.
// KEEP IN STEP: frontend/src/utils/sanitizeHtml.ts and admin-frontend/src/utils/sanitizeHtml.ts
const ALLOWED_TAGS = new Set(
  ('a abbr address article aside b blockquote br caption center cite code col colgroup dd del details dfn div dl dt em ' +
    'figcaption figure font footer h1 h2 h3 h4 h5 h6 header hr i img ins kbd li main mark nav ol p pre q s samp section ' +
    'small span strong style sub summary sup table tbody td tfoot th thead time tr u ul var wbr').split(' '),
);
// Removed with everything inside them. Other unlisted elements (a form, say) are removed but their text is kept.
const DROPPED_TAGS = new Set('script iframe object embed template noscript'.split(' '));
const ALLOWED_ATTRS = new Set(
  ('align alt bgcolor border cellpadding cellspacing cite class color colspan datetime dir face height href id lang open ' +
    'rel role rowspan scope size span src start style target title valign width').split(' '),
);
const URL_ATTRS = new Set(['href', 'src', 'cite']);
const SAFE_PROTOCOLS = new Set(['http:', 'https:', 'mailto:', 'tel:']);
const RASTER_DATA_URI = /^data:image\/(png|jpe?g|gif|webp);/i;

function isSafeUrl(attr: string, value: string): boolean {
  try {
    // new URL() reads the value as a browser does, ignoring tabs, newlines and leading spaces inside the scheme.
    const url = new URL(value, 'https://relative.invalid/');
    return SAFE_PROTOCOLS.has(url.protocol) || (attr === 'src' && RASTER_DATA_URI.test(url.href));
  } catch {
    return false;
  }
}

export function sanitizeHtml(rawHtml: string): string {
  if (!rawHtml.trim()) return '';

  const doc = new DOMParser().parseFromString(rawHtml, 'text/html');

  doc.body.querySelectorAll('*').forEach((el) => {
    // SVG and MathML have their own rules for links and animation, so none of it is kept.
    if (el.namespaceURI !== 'http://www.w3.org/1999/xhtml' || DROPPED_TAGS.has(el.localName)) {
      el.remove();
      return;
    }
    if (!ALLOWED_TAGS.has(el.localName)) {
      el.replaceWith(...Array.from(el.childNodes));
      return;
    }
    for (const attr of Array.from(el.attributes)) {
      const name = attr.name.toLowerCase();
      const allowed = ALLOWED_ATTRS.has(name) || name.startsWith('aria-') || name.startsWith('data-');
      if (!allowed || (URL_ATTRS.has(name) && !isSafeUrl(name, attr.value))) {
        el.removeAttribute(attr.name);
      }
    }
  });

  return doc.body.innerHTML;
}
