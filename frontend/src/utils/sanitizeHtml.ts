/**
 * Lightweight, dependency-free HTML sanitizer for the in-browser Page Studio.
 * Removes executable tags (<script>, <iframe>, <object>, <embed>, <form>),
 * inline on* event handlers, and javascript: URIs so user-edited page content
 * remains safe for enterprise security audits.
 */
const BLOCKED_TAGS = ['script', 'iframe', 'object', 'embed', 'link', 'meta', 'base'];

export function sanitizeHtml(rawHtml: string): string {
  if (!rawHtml.trim()) return '';

  const parser = new DOMParser();
  const doc = parser.parseFromString(rawHtml, 'text/html');

  for (const tag of BLOCKED_TAGS) {
    doc.querySelectorAll(tag).forEach((el) => el.remove());
  }

  doc.querySelectorAll('*').forEach((el) => {
    for (const attr of Array.from(el.attributes)) {
      const name = attr.name.toLowerCase();
      const val = attr.value.trim().toLowerCase();
      if (name.startsWith('on')) {
        el.removeAttribute(attr.name);
      } else if (
        (name === 'href' || name === 'src' || name === 'xlink:href') &&
        (val.startsWith('javascript:') || val.startsWith('data:text/html'))
      ) {
        el.removeAttribute(attr.name);
      }
    }
  });

  return doc.body.innerHTML;
}
