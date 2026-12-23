// Page Studio's simple banner: plain text in one of a few colours, stored as the same sanitized HTML the apps already show.
export const BANNER_COLOURS = {
  info: { label: 'Blue (information)', colour: '#3b82f6' },
  success: { label: 'Green (good news)', colour: '#16a34a' },
  warning: { label: 'Amber (warning)', colour: '#d97706' },
  danger: { label: 'Red (problem)', colour: '#dc2626' },
} as const;

export type BannerColour = keyof typeof BANNER_COLOURS;

export function buildTextBanner(text: string, colour: BannerColour): string {
  if (!text.trim()) return '';
  const div = document.createElement('div');
  const c = BANNER_COLOURS[colour].colour;
  div.setAttribute('data-banner', colour);
  div.setAttribute('style', `padding:10px 14px;border-radius:8px;border-left:4px solid ${c};background:${c}1f`);
  div.textContent = text.trim();
  return div.outerHTML;
}

/** The text and colour of a banner made by buildTextBanner, or null when the HTML was written by hand. */
export function readTextBanner(html: string): { text: string; colour: BannerColour } | null {
  if (!html.trim()) return { text: '', colour: 'info' };
  const body = new DOMParser().parseFromString(html, 'text/html').body;
  const el = body.firstElementChild;
  const colour = el?.getAttribute('data-banner');
  if (body.childNodes.length !== 1 || !el || el.children.length > 0 || !colour || !(colour in BANNER_COLOURS)) return null;
  return { text: el.textContent ?? '', colour: colour as BannerColour };
}
