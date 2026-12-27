import { createContext, useContext } from 'react';
import type { CustomPage, PageOverride } from '../types';

export interface PageContentContextValue {
  overrides: Record<string, PageOverride>;
  customPages: CustomPage[];
  getOverride: (routePath: string) => PageOverride | undefined;
}

export const PageContentContext = createContext<PageContentContextValue | undefined>(undefined);

export function usePageContent(): PageContentContextValue {
  const ctx = useContext(PageContentContext);
  if (!ctx) throw new Error('usePageContent must be used within PageContentProvider');
  return ctx;
}

export function useOptionalPageOverride(routePath: string): PageOverride | undefined {
  const ctx = useContext(PageContentContext);
  return ctx?.getOverride(routePath);
}
