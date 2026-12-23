import { useEffect, useMemo, useState } from 'react';
import { fetchWithFallback } from '../../api/client';
import { useTableControls } from '../../components/useTableControls';
import { casesForAccount } from '../../data/accountCases';
import { CatalogProduct } from '../../data/accountFieldOptions';
import { accountCaseColumns } from '../../data/caseColumns';
import { useShowVendorCases } from '../../data/vendorCases';
import { HotCustomerPeriod, RoleName, SupportCase } from '../../types';

/** This customer's HOT spells, reloaded when hotKey (their HOT state and details) changes. */
export function useHotHistory(accountId: string | undefined, role: RoleName, hotKey: string): HotCustomerPeriod[] {
  const [hotHistory, setHotHistory] = useState<HotCustomerPeriod[]>([]);
  useEffect(() => {
    if (!accountId) return;
    let cancelled = false;
    void fetchWithFallback<HotCustomerPeriod[]>('/accounts/hot-history', role, [])
      .then((res) => !cancelled && setHotHistory(res.data.filter((h) => h.accountId === accountId)))
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [accountId, role, hotKey]);
  return hotHistory;
}

/**
 * SAM Support, Analyst Aligned and L3 Escalation pick from the Intelligence Analyst list; ITXM
 * Specialist from the ITXM Specialist list. Admins and Leads edit the lists (PeopleListsDialog), then call reload.
 */
export function usePeopleLists(role: RoleName) {
  const [analystNames, setAnalystNames] = useState<string[]>([]);
  const [itxmNames, setItxmNames] = useState<string[]>([]);
  const [version, setVersion] = useState(0);
  useEffect(() => {
    let cancelled = false;
    Promise.all([
      fetchWithFallback<{ id: string; name: string }[]>('/account-field-lists/intelligence-analysts', role, []),
      fetchWithFallback<{ id: string; name: string }[]>('/account-field-lists/itxm-specialists', role, []),
    ])
      .then(([analysts, itxm]) => {
        if (cancelled) return;
        setAnalystNames(analysts.data.map((i) => i.name));
        setItxmNames(itxm.data.map((i) => i.name));
      })
      .catch(() => {
        // Leave the dropdowns with just the saved values; saving still works for unchanged fields.
      });
    return () => {
      cancelled = true;
    };
  }, [role, version]);
  return { analystNames, itxmNames, reload: () => setVersion((v) => v + 1) };
}

/** The Product Name dropdown's choices, loaded from the API the first time `wanted` is true. */
export function useProductCatalog(wanted: boolean, role: RoleName) {
  const [productCatalog, setProductCatalog] = useState<CatalogProduct[]>([]);
  const [catalogError, setCatalogError] = useState('');
  const needCatalog = wanted && productCatalog.length === 0;
  useEffect(() => {
    if (!needCatalog) return;
    let cancelled = false;
    fetchWithFallback<CatalogProduct[]>('/account-products/catalog', role, [])
      .then((res) => {
        if (cancelled) return;
        setProductCatalog(res.data);
        setCatalogError(res.data.length === 0 ? 'The product list could not be loaded.' : '');
      })
      .catch(() => {
        if (!cancelled) setCatalogError('The product list could not be loaded.');
      });
    return () => {
      cancelled = true;
    };
  }, [needCatalog, role]);
  return { productCatalog, catalogError };
}

/** Ctrl/Cmd+S calls onSave while enabled. */
export function useSaveShortcut(enabled: boolean, onSave: () => void) {
  // No deps: re-registered each render so onSave always sees the current draft
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && enabled) {
        e.preventDefault();
        onSave();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  });
}

/** The customer's cases; closed ones are hidden until asked for. Lives in the page so sort and filters survive tab switches. */
export function useAccountCases(cases: SupportCase[], accountId: string) {
  const myCases = useMemo(() => casesForAccount(cases, accountId), [cases, accountId]);
  const [showClosed, setShowClosed] = useState(false);
  const [showVendor, setShowVendor] = useShowVendorCases();
  const listed = useMemo(() => (showVendor ? myCases : myCases.filter((c) => !c.isVendorCase)), [myCases, showVendor]);
  const shownCases = useMemo(() => (showClosed ? listed : listed.filter((c) => c.isActive)), [listed, showClosed]);
  const vendorHidden = showVendor ? 0 : myCases.filter((c) => c.isVendorCase && (showClosed || c.isActive)).length;
  const table = useTableControls(shownCases, accountCaseColumns);
  return { myCases, listed, shownCases, showClosed, setShowClosed, showVendor, setShowVendor, vendorHidden, table };
}
