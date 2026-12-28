import React from 'react';

interface TabsProps<T extends string> {
  label: string;
  tabs: { id: T; label: React.ReactNode }[];
  active: T;
  onChange: (id: T) => void;
}

/** One tab list for every page: arrow keys, Home and End move between tabs. */
export function Tabs<T extends string>({ label, tabs, active, onChange }: TabsProps<T>) {
  const onKeyDown = (e: React.KeyboardEvent<HTMLDivElement>) => {
    const at = tabs.findIndex((t) => t.id === active);
    const to = { ArrowRight: at + 1, ArrowLeft: at - 1, Home: 0, End: tabs.length - 1 }[e.key];
    if (to === undefined) return;
    e.preventDefault();
    const next = (to + tabs.length) % tabs.length;
    onChange(tabs[next].id);
    e.currentTarget.querySelectorAll<HTMLElement>('[role=tab]')[next].focus();
  };
  return (
    <div className="tabs" role="tablist" aria-label={label} onKeyDown={onKeyDown}>
      {tabs.map((t) => (
        <button
          key={t.id}
          type="button"
          role="tab"
          id={`tab-${t.id}`}
          aria-selected={active === t.id}
          aria-controls={active === t.id ? `panel-${t.id}` : undefined}
          tabIndex={active === t.id ? 0 : -1}
          className={`tab-btn ${active === t.id ? 'active' : ''}`}
          onClick={() => onChange(t.id)}
        >
          {t.label}
        </button>
      ))}
    </div>
  );
}

/** What the active tab shows. `tab` is null where a page has no tab list. */
export const TabPanel: React.FC<{ tab: string | null; children: React.ReactNode }> = ({ tab, children }) =>
  tab === null ? (
    <div>{children}</div>
  ) : (
    <div role="tabpanel" id={`panel-${tab}`} aria-labelledby={`tab-${tab}`}>
      {children}
    </div>
  );
