import { RoleName } from '../types';

export interface ApiResult<T> {
  data: T;
  fromApi: boolean;
}

const ROLE_USER_MAP: Record<RoleName, string> = {
  Admin: 'Alex Morgan (Dev Admin)',
  Lead: 'Samira Patel (Dev Lead)',
  Consultant: 'Jordan Reed (Dev Consultant)',
  Support: 'Casey Brooks (Dev Support)',
  CJT: 'Taylor Green (Dev CJT)',
  ReadOnly: 'Riley Quinn (Read-Only)',
};

export function isLocalDevHost(): boolean {
  if (typeof window === 'undefined') return false;
  return window.location.hostname === 'localhost' || window.location.hostname === '127.0.0.1';
}

function buildHeaders(role: RoleName, contentType?: string): Record<string, string> {
  const headers: Record<string, string> = {};
  if (contentType) {
    headers['Content-Type'] = contentType;
  }
  if (isLocalDevHost()) {
    headers['X-Dev-Role'] = role;
    headers['X-Dev-User'] = ROLE_USER_MAP[role];
  }
  return headers;
}

function handleUnauthorized(): never {
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new CustomEvent('samsync:unauthorized'));
  }
  throw new Error('Authentication required. Please sign in again.');
}

async function fetchWithTimeout(
  input: string,
  init: RequestInit,
  timeoutMs = 10000
): Promise<Response> {
  const controller = new AbortController();
  const timeout = window.setTimeout(() => controller.abort(), timeoutMs);
  try {
    return await fetch(input, {
      ...init,
      credentials: 'include',
      signal: controller.signal,
    });
  } finally {
    window.clearTimeout(timeout);
  }
}

export async function fetchWithFallback<T>(
  endpoint: string,
  role: RoleName,
  fallback: T
): Promise<ApiResult<T>> {
  try {
    const res = await fetchWithTimeout(`/api${endpoint}`, {
      headers: buildHeaders(role),
    });

    if (res.status === 401) {
      handleUnauthorized();
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        throw new Error(`API error ${res.status}`);
      }
      return { data: fallback, fromApi: false };
    }

    const data = (await res.json()) as T;
    return { data, fromApi: true };
  } catch (err) {
    if (err instanceof Error && err.message.startsWith('Authentication required')) {
      throw err;
    }
    if (!isLocalDevHost()) {
      throw err instanceof Error ? err : new Error('Failed to load data from API');
    }
    return { data: fallback, fromApi: false };
  }
}

export async function postWithFallback<TReq, TRes>(
  endpoint: string,
  role: RoleName,
  body: TReq,
  localFallback: () => TRes
): Promise<ApiResult<TRes>> {
  try {
    const res = await fetchWithTimeout(`/api${endpoint}`, {
      method: 'POST',
      headers: buildHeaders(role, 'application/json'),
      body: JSON.stringify(body),
    });

    if (res.status === 401) {
      handleUnauthorized();
    }

    if (res.status === 403) {
      const msg = await res.json().catch(() => ({ error: 'Forbidden for current role' }));
      throw new Error(msg.error || 'Forbidden for current role');
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        const msg = await res.json().catch(() => ({ error: `API error ${res.status}` }));
        throw new Error(msg.error || `API error ${res.status}`);
      }
      return { data: localFallback(), fromApi: false };
    }

    const data = (await res.json()) as TRes;
    return { data, fromApi: true };
  } catch (err) {
    if (
      err instanceof Error &&
      (err.message.includes('Forbidden') ||
        err.message.includes('Authentication required') ||
        !isLocalDevHost())
    ) {
      throw err;
    }
    return { data: localFallback(), fromApi: false };
  }
}

export async function putWithFallback<TReq, TRes>(
  endpoint: string,
  role: RoleName,
  body: TReq,
  localFallback: () => TRes
): Promise<ApiResult<TRes>> {
  try {
    const res = await fetchWithTimeout(`/api${endpoint}`, {
      method: 'PUT',
      headers: buildHeaders(role, 'application/json'),
      body: JSON.stringify(body),
    });

    if (res.status === 401) {
      handleUnauthorized();
    }

    if (res.status === 403) {
      const msg = await res.json().catch(() => ({ error: 'Forbidden for current role' }));
      throw new Error(msg.error || 'Forbidden for current role');
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        const msg = await res.json().catch(() => ({ error: `API error ${res.status}` }));
        throw new Error(msg.error || `API error ${res.status}`);
      }
      return { data: localFallback(), fromApi: false };
    }

    const data = (await res.json()) as TRes;
    return { data, fromApi: true };
  } catch (err) {
    if (
      err instanceof Error &&
      (err.message.includes('Forbidden') ||
        err.message.includes('Authentication required') ||
        !isLocalDevHost())
    ) {
      throw err;
    }
    return { data: localFallback(), fromApi: false };
  }
}

export async function deleteWithFallback<TRes>(
  endpoint: string,
  role: RoleName,
  localFallback: () => TRes
): Promise<ApiResult<TRes>> {
  try {
    const res = await fetchWithTimeout(`/api${endpoint}`, {
      method: 'DELETE',
      headers: buildHeaders(role),
    });

    if (res.status === 401) {
      handleUnauthorized();
    }

    if (res.status === 403) {
      const msg = await res.json().catch(() => ({ error: 'Forbidden for current role' }));
      throw new Error(msg.error || 'Forbidden for current role');
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        const msg = await res.json().catch(() => ({ error: `API error ${res.status}` }));
        throw new Error(msg.error || `API error ${res.status}`);
      }
      return { data: localFallback(), fromApi: false };
    }

    const data = (await res.json()) as TRes;
    return { data, fromApi: true };
  } catch (err) {
    if (
      err instanceof Error &&
      (err.message.includes('Forbidden') ||
        err.message.includes('Authentication required') ||
        !isLocalDevHost())
    ) {
      throw err;
    }
    return { data: localFallback(), fromApi: false };
  }
}

export async function apiJson<T>(
  endpoint: string,
  role: RoleName,
  options: { method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'; body?: unknown } = {}
): Promise<T> {
  const hasBody = options.body !== undefined;
  const res = await fetchWithTimeout(`/api${endpoint}`, {
    method: options.method ?? 'GET',
    headers: buildHeaders(role, hasBody ? 'application/json' : undefined),
    body: hasBody ? JSON.stringify(options.body) : undefined,
  });

  if (res.status === 401) {
    handleUnauthorized();
  }

  if (res.status === 403) {
    const msg = await res.json().catch(() => ({ error: 'Forbidden for current role' }));
    throw new Error(msg.error || 'Forbidden for current role');
  }

  if (!res.ok) {
    const msg = await res.json().catch(() => ({ error: `API error ${res.status}` }));
    throw new Error(msg.error || `API error ${res.status}`);
  }

  if (res.status === 204) {
    return undefined as T;
  }

  return (await res.json()) as T;
}
