import React, { useCallback, useEffect, useLayoutEffect, useRef } from 'react';
import { glide } from '../utils/motion';

/** The menu's highlight. It sits behind the page you're on and slides to the next one. Goes last inside .nav-list */
export const NavPill: React.FC = () => {
  const pill = useRef<HTMLSpanElement>(null);
  const was = useRef<{ item: Element; y: number } | null>(null);

  const place = useCallback(() => {
    const el = pill.current;
    if (!el) return;
    const item = el.parentElement!.querySelector<HTMLElement>('.nav-item.active');
    el.hidden = !item;
    if (!item) {
      was.current = null;
      return;
    }
    const y = item.offsetTop;
    el.style.transform = `translateY(${y}px)`;
    el.style.height = `${item.offsetHeight}px`;
    // Only when the page changed: folding the menu or resizing just puts it in place
    if (was.current && was.current.item !== item) glide(el, was.current.y, y);
    was.current = { item, y };
  }, []);

  // Every time the menu draws: the page, the role and the custom pages all move things
  useLayoutEffect(place);

  useEffect(() => {
    if (typeof ResizeObserver !== 'function') return;
    const watch = new ResizeObserver(place);
    watch.observe(pill.current!.parentElement!);
    return () => watch.disconnect();
  }, [place]);

  return <span className="nav-pill" ref={pill} aria-hidden="true" hidden />;
};
