import React, { createContext, useContext, useEffect, useState } from 'react';
import { CustomPage, PageOverride } from '../types';

const STORAGE_KEY = 'samsync_page_studio_v1';

export interface BuiltInPageMeta {
  routePath: string;
  defaultTitle: string;
  defaultDescription: string;
}

export const BUILT_IN_PAGES: BuiltInPageMeta[] = [
  { routePath: '/', defaultTitle: 'HomePage', defaultDescription: 'SAMSync 2.0 workspace overview and onboarding guide.' },
  { routePath: '/accounts', defaultTitle: 'Accounts', defaultDescription: 'Customer CRM records, managed service tiers, and HOT customer flags.' },
  { routePath: '/consultancy', defaultTitle: 'Consultancy', defaultDescription: 'Consultancy projects, order references, and delivery status.' },
  { routePath: '/tasks', defaultTitle: 'Consultancy Tasks', defaultDescription: 'Task-level tracking for active consultancy projects.' },
  { routePath: '/documents', defaultTitle: 'Documents', defaultDescription: 'Healthcheck and Buildsheet section configuration.' },
  { routePath: '/servers', defaultTitle: 'Server Overview', defaultDescription: 'Hosted server health, storage, services, and automation RAG status.' },
  { routePath: '/reporting', defaultTitle: 'Reporting', defaultDescription: 'Joined Account, Product, and Renewal reporting view.' },
  { routePath: '/bugs-features', defaultTitle: 'Bugs & Features', defaultDescription: 'Internal issue and enhancement tracker.' },
  { routePath: '/cases', defaultTitle: 'Cases', defaultDescription: 'Support cases and priority tracking.' },
  { routePath: '/mappings', defaultTitle: 'SN Account Mappings', defaultDescription: 'ServiceNow account reconciliation queue.' },
  { routePath: '/users', defaultTitle: 'Users & RBAC', defaultDescription: 'Internal user roster and 5-role permission matrix.' },
];

interface StoredStudioState {
  overrides: Record<string, PageOverride>;
  customPages: CustomPage[];
}

const DEFAULT_CUSTOM_PAGES: CustomPage[] = [
  {
    slug: 'team-announcements',
    title: 'Team Announcements (Editable)',
    description: 'Example custom page created and editable directly inside the browser.',
    htmlContent: `<div style="background:#eff6ff;border:1px solid #bfdbfe;border-left:4px solid #2563eb;padding:14px 16px;border-radius:6px;margin-bottom:14px;">
  <h3 style="margin:0 0 6px 0;color:#0f2744;">Welcome to SAMSync In-Browser Page Studio</h3>
  <p style="margin:0;color:#1e3a8a;">Admins can edit this page's HTML &amp; inline styles right inside the browser—no source code deployment needed. Executable &lt;script&gt; tags are automatically stripped for security audit compliance.</p>
</div>
<div style="display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:12px;">
  <div style="background:#ffffff;border:1px solid #e2e8f0;border-radius:8px;padding:14px;">
    <strong style="color:#0f2744;">Q4 Healthcheck Freeze</strong>
    <p style="margin:6px 0 0;color:#64748b;font-size:13px;">Submit final buildsheet updates before Friday 16:00 GMT.</p>
  </div>
  <div style="background:#ffffff;border:1px solid #e2e8f0;border-radius:8px;padding:14px;">
    <strong style="color:#0f2744;">ServiceNow Pilot</strong>
    <p style="margin:6px 0 0;color:#64748b;font-size:13px;">Account mapping review happens every Tuesday at 10:00.</p>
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
  const [state, setState] = useState<StoredStudioState>(loadInitialState);

  useEffect(() => {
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
  };

  const resetOverride = (routePath: string) => {
    setState((prev) => {
      const next = { ...prev.overrides };
      delete next[routePath];
      return { ...prev, overrides: next };
    });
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
  };

  const deleteCustomPage = (slug: string) => {
    setState((prev) => ({
      ...prev,
      customPages: prev.customPages.filter((p) => p.slug !== slug),
    }));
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
