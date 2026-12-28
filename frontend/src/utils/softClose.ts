import { calm, ghost, LEAVE_MS } from './motion';

// Every box and side panel fades away when it closes instead of vanishing, in one place so new ones get it too.
// React takes it off the page at once, so nothing waits: this shows a picture of it for a moment longer.
const BACKDROP = '.overlay, .overlay-center';

export function installSoftClose(): () => void {
  // Taking something off the page forgets how far down it was scrolled
  const scrolled = new WeakMap<Element, number>();
  const onScroll = (e: Event) => {
    if (e.target instanceof Element) scrolled.set(e.target, e.target.scrollTop);
  };

  const observer = new MutationObserver((records) => {
    for (const { removedNodes } of records) {
      for (const el of removedNodes) {
        if (!(el instanceof HTMLElement) || !el.matches(BACKDROP) || el.isConnected || calm()) continue;
        // One box straight after another: the new one is already in its place
        if ([...document.querySelectorAll(BACKDROP)].some((o) => !o.closest('.leaving, .page-ghost'))) continue;
        const g = ghost('leaving');
        g.append(el);
        document.body.append(g);
        el.querySelectorAll('*').forEach((x) => {
          const top = scrolled.get(x);
          if (top) x.scrollTop = top;
        });
        window.setTimeout(() => g.remove(), LEAVE_MS);
      }
    }
  });

  observer.observe(document.body, { childList: true, subtree: true });
  document.addEventListener('scroll', onScroll, true);
  return () => {
    observer.disconnect();
    document.removeEventListener('scroll', onScroll, true);
  };
}
