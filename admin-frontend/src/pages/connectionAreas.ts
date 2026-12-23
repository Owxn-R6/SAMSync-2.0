import { PlatformConnection } from '../types';
import { isPlatform, VENDORS } from './vendors';

// The Connections page's two top-level views (issue #421). The choice is kept in this browser, per admin
export type ConnectionsView = 'category' | 'list';
const viewKey = (adminId: string | undefined) => `samsync_connections_view:${adminId ?? ''}`;

export function loadView(adminId: string | undefined): ConnectionsView {
  try {
    return localStorage.getItem(viewKey(adminId)) === 'list' ? 'list' : 'category';
  } catch {
    return 'category';
  }
}

export function saveView(adminId: string | undefined, view: ConnectionsView) {
  try {
    localStorage.setItem(viewKey(adminId), view);
  } catch {
    // Private mode: the choice just isn't remembered
  }
}

export interface Area {
  key: string;
  name: string;
  link: string;
}

// The vendor and platform a connection sits under on the category view, e.g. "Flexera › Snow Atlas"
export function areaOf(c: Pick<PlatformConnection, 'platformType'>): Area {
  for (const v of VENDORS) {
    const p = v.platforms.find((x) => isPlatform(c, x));
    if (p) {
      return {
        key: `${v.slug}/${p.slug}`,
        name: v.platforms.length > 1 ? `${v.name} › ${p.name}` : v.name,
        link: v.platforms.length > 1 ? `/connections/${v.slug}/${p.slug}` : `/connections/${v.slug}`,
      };
    }
  }
  return { key: c.platformType, name: c.platformType, link: '/connections' };
}

/** Groups items by their connection's area, in the category view's order. Items whose connection isn't known are left out. */
export function groupByArea<T>(items: T[], connectionOf: (item: T) => PlatformConnection | undefined): [Area, T[]][] {
  const order = VENDORS.flatMap((v) => v.platforms.map((p) => `${v.slug}/${p.slug}`));
  const groups = new Map<string, [Area, T[]]>();
  for (const item of items) {
    const c = connectionOf(item);
    if (!c) continue;
    const area = areaOf(c);
    const group = groups.get(area.key) ?? groups.set(area.key, [area, []]).get(area.key)!;
    group[1].push(item);
  }
  const rank = (k: string) => (order.includes(k) ? order.indexOf(k) : order.length);
  return [...groups.values()].sort((a, b) => rank(a[0].key) - rank(b[0].key) || a[0].name.localeCompare(b[0].name));
}
