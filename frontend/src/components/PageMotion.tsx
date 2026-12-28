import React from 'react';
import { prefetchRoute } from '../routePrefetch';
import { before, moveKind, playMove, type Before } from '../utils/motion';

interface Props {
  path: string;
  /** This visit's own key, so going back finds where that visit was scrolled to */
  visit: string;
  /** The browser's back or forward button */
  back: boolean;
  children: React.ReactNode;
}

/** Wraps the page, and moves it when it changes (utils/motion.ts). A class, because only a class can look at the old page just before it goes.
    It also puts the page at the right height: a new page at the top, one you go back to where you left it */
export class PageMotion extends React.Component<Props> {
  private page = React.createRef<HTMLDivElement>();
  private places = new Map<string, number>();

  // The browser would scroll the old page before the new one is there. Handed back when leaving Sync, so a reload keeps its place
  private browserScrolls = () => {
    window.history.scrollRestoration = 'auto';
  };
  private wePlace = () => {
    window.history.scrollRestoration = 'manual';
  };

  componentDidMount() {
    this.wePlace();
    window.addEventListener('pagehide', this.browserScrolls);
    window.addEventListener('pageshow', this.wePlace);
    if (!this.props.back) window.scrollTo(0, 0);
  }

  componentWillUnmount() {
    window.removeEventListener('pagehide', this.browserScrolls);
    window.removeEventListener('pageshow', this.wePlace);
    this.browserScrolls();
  }

  getSnapshotBeforeUpdate(prev: Props): Before | null {
    return prev.path !== this.props.path && this.page.current ? before(this.page.current) : null;
  }

  componentDidUpdate(prev: Props, _state: unknown, was: Before | null) {
    const page = this.page.current;
    if (!was || !page) return;
    const { path, visit, back } = this.props;
    this.places.set(prev.visit, was.scroll);
    this.places.set(prev.path, was.scroll);
    const kind = moveKind(prev.path, path, back, was.menu);
    window.scrollTo(0, (back ? this.places.get(visit) : kind === 'out' ? this.places.get(path) : 0) ?? 0);
    playMove(kind, was, prev.path, page);
  }

  // Fetches the page behind a link as the mouse or keyboard reaches it, so it's ready to open
  private ready = (e: React.SyntheticEvent) => {
    const link = (e.target as Element).closest('a');
    if (link && link.origin === window.location.origin) prefetchRoute(link.pathname);
  };

  render() {
    return (
      <div className="page-motion" ref={this.page} onMouseOver={this.ready} onFocus={this.ready}>
        {this.props.children}
      </div>
    );
  }
}
