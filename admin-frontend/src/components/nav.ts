import { Activity, BookOpen, CalendarClock, Cable, Code2, Database, FileText, KeyRound, ListChecks, LucideIcon, Settings, ShieldCheck, Upload, Users, Workflow } from 'lucide-react';

export interface NavPage {
  to: string;
  label: string;
  icon: LucideIcon;
}

/** Always on top of the menu, outside the groups. */
export const HOME: NavPage = { to: '/', label: 'Overview', icon: ShieldCheck };

export const GROUPS: { id: string; label: string; pages: NavPage[] }[] = [
  {
    id: 'people',
    label: 'People',
    pages: [
      { to: '/users', label: 'Users & Access', icon: Users },
      { to: '/api-clients', label: 'API Access', icon: KeyRound },
    ],
  },
  {
    id: 'integrations',
    label: 'Integrations',
    pages: [
      { to: '/connections', label: 'Connections', icon: Cable },
      { to: '/import', label: 'Import', icon: Upload },
    ],
  },
  {
    id: 'automation',
    label: 'Automation',
    pages: [
      { to: '/automation', label: 'Rules', icon: Workflow },
      { to: '/scheduled-jobs', label: 'Scheduled jobs', icon: CalendarClock },
    ],
  },
  {
    id: 'content',
    label: 'Content & lists',
    pages: [
      { to: '/document-studio', label: 'Document Studio', icon: FileText },
      { to: '/pages', label: 'Page Studio', icon: Code2 },
      { to: '/lists', label: 'Lists & templates', icon: ListChecks },
    ],
  },
  {
    id: 'system',
    label: 'System',
    pages: [
      { to: '/settings', label: 'Settings', icon: Settings },
      { to: '/audit', label: 'Audit Log', icon: Activity },
      { to: '/database', label: 'Database', icon: Database },
      { to: '/docs', label: 'Documentation', icon: BookOpen },
    ],
  },
];

const under = (path: string, to: string) => path === to || path.startsWith(`${to}/`);
export const pageAt = (path: string) => [HOME, ...GROUPS.flatMap((g) => g.pages)].find((p) => under(path, p.to));
export const groupAt = (path: string) => GROUPS.find((g) => g.pages.some((p) => under(path, p.to)))?.id;

// The tabs and cards inside pages. Card ids are the ones SettingsPage and ListsPage put on them
const PARTS: Record<string, [string, string][]> = {
  '/users': [
    ['Access requests', '?tab=requests'],
    ['Impersonation logs', '?tab=impersonation'],
    ['Role matrix', '?tab=rbac'],
  ],
  '/connections': [
    ['Data it reads', '?tab=datasets'],
    ['Outbound queue and test logs', '?tab=operations'],
    ['Server monitor', '?tab=server-monitor'],
  ],
  '/automation': [['Job runs and watermarks', '?tab=runs']],
  '/document-studio': [
    ['Reusable section library', '?tab=sections'],
    ['Brand themes and images', '?tab=themes'],
    ['Generated documents and history', '?tab=history'],
  ],
  '/lists': [
    ['Dropdown lists', '#dropdown-lists'],
    ['Email draft templates', '#email-templates'],
    ['Playbooks', '#playbooks'],
    ['Consultancy project templates', '#project-templates'],
  ],
  '/settings': [
    ['Data mode (live or demo)', '#data-mode'],
    ['AI case summaries', '#ai-summaries'],
    ['Retention', '#retention'],
    ['Statement of Work approval', '#sow-approval'],
    ['SLA policies', '#sla-policies'],
    ['Customer warning signs (health score)', '#health-score'],
    ['Account managers', '#account-managers'],
    ['Notification delivery', '#notification-delivery'],
  ],
  '/audit': [
    ['ORBIT audit', '?tab=orbit'],
    ['All audit entries', '?tab=everything'],
  ],
};

export interface NavEntry {
  label: string;
  to: string;
  group: string;
  /** The page a tab or card is on; empty for a page itself. */
  page: string;
}

export const ENTRIES: NavEntry[] = [
  { label: HOME.label, to: HOME.to, group: '', page: '' },
  ...GROUPS.flatMap((g) =>
    g.pages.flatMap((p) => [
      { label: p.label, to: p.to, group: g.id, page: '' },
      ...(PARTS[p.to] ?? []).map(([label, suffix]) => ({ label, to: p.to + suffix, group: g.id, page: p.label })),
    ])
  ),
];

/** Every typed word must be in the name, its page or its group. */
export function searchNav(query: string): NavEntry[] {
  const words = query.toLowerCase().split(/\s+/).filter(Boolean);
  if (!words.length) return [];
  return ENTRIES.filter((e) => {
    const text = `${e.label} ${e.page} ${GROUPS.find((g) => g.id === e.group)?.label ?? ''}`.toLowerCase();
    return words.every((w) => text.includes(w));
  });
}
