/** Issue #137: section-level text diff of two rendered document versions. */

export type DiffLine = { type: 'added' | 'removed'; text: string };
export type SectionDiff = { title: string; status: 'added' | 'removed' | 'changed'; lines: DiffLine[] };

const BLOCK = new Set(
  'ADDRESS ARTICLE BLOCKQUOTE BR CAPTION DD DIV DL DT FIGURE H1 H2 H3 H4 H5 H6 HR LI OL P PRE SECTION TABLE TBODY TFOOT THEAD TR UL'.split(' '),
);

/** The visible text of an element, one line per block; table cells share their row's line. */
const textLines = (root: Element): string[] => {
  const lines: string[] = [];
  let buffer = '';
  const flush = () => {
    const line = buffer.replace(/\s+/g, ' ').replace(/^[ |]+|[ |]+$/g, '');
    if (line) lines.push(line);
    buffer = '';
  };
  const walk = (node: Node) => {
    if (node.nodeType === Node.TEXT_NODE) buffer += node.textContent;
    if (node.nodeType !== Node.ELEMENT_NODE) return;
    const tag = (node as Element).tagName;
    if (tag === 'STYLE' || tag === 'SCRIPT') return;
    if (BLOCK.has(tag)) flush();
    node.childNodes.forEach(walk);
    if (tag === 'TD' || tag === 'TH') buffer += ' | ';
    if (BLOCK.has(tag)) flush();
  };
  walk(root);
  flush();
  return lines;
};

/** The cover and each document section. Page headers and footers are left out: they repeat the date and version. */
const sections = (html: string): Map<string, { title: string; lines: string[] }> => {
  // DOMParser never runs scripts or loads images, and only text is taken from it.
  const doc = new DOMParser().parseFromString(html, 'text/html');
  const result = new Map<string, { title: string; lines: string[] }>();
  doc.querySelectorAll('.cover-page, section.doc-section').forEach((el) => {
    const cover = el.classList.contains('cover-page');
    const sectionKey = cover ? 'Cover page' : el.getAttribute('data-section-key') || el.id;
    let key = sectionKey;
    for (let n = 2; result.has(key); n += 1) key = `${sectionKey}#${n}`;
    const heading = cover ? null : el.querySelector('h1, h2, h3, h4, h5, h6');
    result.set(key, { title: heading?.textContent?.trim() || sectionKey, lines: textLines(el) });
  });
  return result;
};

/** Removed and added lines, from the longest common subsequence. */
export const diffLines = (before: string[], after: string[]): DiffLine[] => {
  let start = 0;
  while (start < before.length && start < after.length && before[start] === after[start]) start += 1;
  let endA = before.length;
  let endB = after.length;
  while (endA > start && endB > start && before[endA - 1] === after[endB - 1]) {
    endA -= 1;
    endB -= 1;
  }
  const a = before.slice(start, endA);
  const b = after.slice(start, endB);
  const removed = (text: string): DiffLine => ({ type: 'removed', text });
  const added = (text: string): DiffLine => ({ type: 'added', text });
  // shortcut: a very large rewrite is shown as all removed then all added; use a Myers diff if that happens in practice.
  if (a.length * b.length > 4_000_000) return [...a.map(removed), ...b.map(added)];

  const common = Array.from({ length: a.length + 1 }, () => new Array<number>(b.length + 1).fill(0));
  for (let i = a.length - 1; i >= 0; i -= 1)
    for (let j = b.length - 1; j >= 0; j -= 1)
      common[i][j] = a[i] === b[j] ? common[i + 1][j + 1] + 1 : Math.max(common[i + 1][j], common[i][j + 1]);
  const out: DiffLine[] = [];
  let i = 0;
  let j = 0;
  while (i < a.length || j < b.length) {
    if (i < a.length && j < b.length && a[i] === b[j]) {
      i += 1;
      j += 1;
    } else if (i < a.length && (j === b.length || common[i + 1][j] >= common[i][j + 1])) out.push(removed(a[i++]));
    else out.push(added(b[j++]));
  }
  return out;
};

/** The sections that differ, in the newer version's order, with removed sections last. */
export const diffDocuments = (beforeHtml: string, afterHtml: string): SectionDiff[] => {
  const before = sections(beforeHtml);
  const after = sections(afterHtml);
  const keys = [...after.keys(), ...[...before.keys()].filter((k) => !after.has(k))];
  return keys.flatMap((key) => {
    const a = before.get(key);
    const b = after.get(key);
    const lines = diffLines(a?.lines ?? [], b?.lines ?? []);
    if (lines.length === 0) return [];
    const status = !a ? 'added' : !b ? 'removed' : 'changed';
    return [{ title: (b ?? a)!.title, status, lines } satisfies SectionDiff];
  });
};

/** A field value arrives as JSON text, or null when that version didn't have the field. */
export const fieldValue = (json: string | null): string => {
  if (json === null) return '(not set)';
  const value: unknown = JSON.parse(json);
  return value === '' || value === null ? '(empty)' : String(value);
};
