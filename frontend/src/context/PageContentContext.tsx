import React, { createContext, useContext, useEffect, useRef, useState } from 'react';
import {
  deleteWithFallback,
  fetchWithFallback,
  isLocalDevHost,
  postWithFallback,
  putWithFallback,
} from '../api/client';
import { useRole } from '../auth/RoleContext';
import { CustomPage, PageOverride } from '../types';

const STORAGE_KEY = 'samsync_page_studio_v1';

export interface BuiltInPageMeta {
  routePath: string;
  defaultTitle: string;
  defaultDescription: string;
}

export const BUILT_IN_PAGES: BuiltInPageMeta[] = [
  { routePath: '/', defaultTitle: 'Home', defaultDescription: 'SAM workspace overview and onboarding guide.' },
  { routePath: '/accounts', defaultTitle: 'Accounts', defaultDescription: 'Customer CRM records, managed service tiers, and HOT customer flags.' },
  { routePath: '/consultancy', defaultTitle: 'Consultancy', defaultDescription: 'Consultancy projects, order references, and delivery status.' },
  { routePath: '/tasks', defaultTitle: 'Consultancy Tasks', defaultDescription: 'Task-level tracking for active consultancy projects.' },
  { routePath: '/documents', defaultTitle: 'Documents', defaultDescription: 'Healthcheck and Buildsheet section configuration.' },
  { routePath: '/servers', defaultTitle: 'Server Overview', defaultDescription: 'Hosted server health, storage, services, and automation status.' },
  { routePath: '/reporting', defaultTitle: 'Reporting', defaultDescription: 'Joined Account, Product, and Renewal reporting view.' },
  { routePath: '/bugs-features', defaultTitle: 'Bugs & Features', defaultDescription: 'Internal issue and enhancement tracker.' },
  { routePath: '/cases', defaultTitle: 'Cases', defaultDescription: 'Support cases and priority tracking.' },
  { routePath: '/mappings', defaultTitle: 'ServiceNow Mappings', defaultDescription: 'ServiceNow account reconciliation queue.' },
  { routePath: '/users', defaultTitle: 'User Management', defaultDescription: 'Administration of user accounts, RBAC roles, access requests, and impersonation auditing.' },
  { routePath: '/automation', defaultTitle: 'Automation Editor', defaultDescription: 'Build scheduled or event-driven platform rules, inspect job history, and manage sync watermarks.' },
];

interface StoredStudioState {
  overrides: Record<string, PageOverride>;
  customPages: CustomPage[];
}

const DEFAULT_CUSTOM_PAGES: CustomPage[] = [
  {
    slug: 'team-announcements',
    title: 'Team Announcements',
    description: 'Editable team announcements and operational reminders.',
    htmlContent: `<div style="background:var(--info-bg);border:1px solid var(--info-border);padding:14px 16px;border-radius:6px;margin-bottom:14px;">
  <h3 style="margin:0 0 6px 0;color:var(--text);">Welcome to SAMSync Page Studio</h3>
  <p style="margin:0;color:var(--info-fg);">Admins can edit this page's HTML &amp; inline styles right inside the browser—no source code deployment needed. Executable &lt;script&gt; tags are automatically stripped for security audit compliance.</p>
</div>
<div style="display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:12px;">
  <div style="background:var(--surface);border:1px solid var(--border);border-radius:8px;padding:14px;">
    <strong style="color:var(--text);">Q4 Healthcheck Freeze</strong>
    <p style="margin:6px 0 0;color:var(--muted);font-size:13px;">Submit final buildsheet updates before Friday 16:00 GMT.</p>
  </div>
  <div style="background:var(--surface);border:1px solid var(--border);border-radius:8px;padding:14px;">
    <strong style="color:var(--text);">ServiceNow Mapping Review</strong>
    <p style="margin:6px 0 0;color:var(--muted);font-size:13px;">Account mapping review happens every Tuesday at 10:00.</p>
  </div>
</div>`,
    updatedBy: 'Owen Harrison (Admin)',
    updatedAt: '2026-12-02',
  },
];

interface PageContentContextValue {
  overrides: Record<string, PageOverride>;
  customPages: CustomPage[];
  getOverride: (routePath: string) => PageOverride | undefined;
  saveOverride: (override: PageOverride) => void;
  resetOverride: (routePath: string) => void;
  saveCustomPage: (page: CustomPage) => void;
  deleteCustomPage: (slug: string) => void;
  exportLayoutJson: () => string;
  importLayoutJson: (jsonText: string) => void;
}

const PageContentContext = createContext<PageContentContextValue | undefined>(undefined);

function loadInitialState(): StoredStudioState {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw) as StoredStudioState;
      return {
        overrides: parsed.overrides ?? {},
        customPages: parsed.customPages ?? DEFAULT_CUSTOM_PAGES,
      };
    }
  } catch {
    // Ignore invalid local storage state
  }
  return { overrides: {}, customPages: DEFAULT_CUSTOM_PAGES };
}

export const PageContentProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { role, authStatus } = useRole();
  const [state, setState] = useState<StoredStudioState>(loadInitialState);
  const isFirstRender = useRef(true);

  useEffect(() => {
    if (authStatus !== 'authenticated' && !(authStatus === 'local_demo' && isLocalDevHost())) {
      return;
    }

    let cancelled = false;
    void fetchWithFallback<StoredStudioState>('/pages', role, loadInitialState())
      .then((res) => {
        if (cancelled || !res.fromApi) return;
        setState({
          overrides: res.data.overrides ?? {},
          customPages: Array.isArray(res.data.customPages) ? res.data.customPages : [],
        });
      })
      .catch(() => {
        // Keep local cache when backend is unreachable in local dev
      });

    return () => {
      cancelled = true;
    };
  }, [role, authStatus]);

  useEffect(() => {
    if (isFirstRender.current) {
      isFirstRender.current = false;
      return;
    }
    try {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
    } catch {
      // Ignore quota errors
    }
  }, [state]);

  const getOverride = (routePath: string) => state.overrides[routePath];

  const saveOverride = (override: PageOverride) => {
    setState((prev) => ({
      ...prev,
      overrides: {
        ...prev.overrides,
        [override.routePath]: override,
      },
    }));
    void putWithFallback<PageOverride, PageOverride>(
      '/pages/overrides',
      role,
      override,
      () => override
    ).catch(() => {});
  };

  const resetOverride = (routePath: string) => {
    setState((prev) => {
      const next = { ...prev.overrides };
      delete next[routePath];
      return { ...prev, overrides: next };
    });
    void deleteWithFallback<{ removed?: boolean }>(
      `/pages/overrides?routePath=${encodeURIComponent(routePath)}`,
      role,
      () => ({ removed: true })
    ).catch(() => {});
  };

  const saveCustomPage = (page: CustomPage) => {
    setState((prev) => {
      const exists = prev.customPages.some((p) => p.slug === page.slug);
      return {
        ...prev,
        customPages: exists
          ? prev.customPages.map((p) => (p.slug === page.slug ? page : p))
          : [...prev.customPages, page],
      };
    });
    void postWithFallback<CustomPage, CustomPage>(
      '/pages/custom',
      role,
      page,
      () => page
    ).catch(() => {});
  };

  const deleteCustomPage = (slug: string) => {
    setState((prev) => ({
      ...prev,
      customPages: prev.customPages.filter((p) => p.slug !== slug),
    }));
    void deleteWithFallback<{ removed?: boolean }>(
      `/pages/custom/${encodeURIComponent(slug)}`,
      role,
      () => ({ removed: true })
    ).catch(() => {});
  };

  const exportLayoutJson = () => JSON.stringify(state, null, 2);

  const importLayoutJson = (jsonText: string) => {
    const parsed = JSON.parse(jsonText) as StoredStudioState;
    setState({
      overrides: parsed.overrides ?? {},
      customPages: Array.isArray(parsed.customPages) ? parsed.customPages : [],
    });
  };

  return (
    <PageContentContext.Provider
      value={{
        overrides: state.overrides,
        customPages: state.customPages,
        getOverride,
        saveOverride,
        resetOverride,
        saveCustomPage,
        deleteCustomPage,
        exportLayoutJson,
        importLayoutJson,
      }}
    >
      {children}
    </PageContentContext.Provider>
  );
};

export function usePageContent(): PageContentContextValue {
  const ctx = useContext(PageContentContext);
  if (!ctx) throw new Error('usePageContent must be used within PageContentProvider');
  return ctx;
}
