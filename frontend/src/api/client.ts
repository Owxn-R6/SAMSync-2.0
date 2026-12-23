import { RoleName } from '../types';
import { checkConnection } from './connection';

export interface ApiResult<T> {
  data: T;
  fromApi: boolean;
}

export class ApiError extends Error {
  status: number;
  data?: unknown;

  constructor(message: string, status: number, data?: unknown) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.data = data;
  }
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

/**
 * SAMSync.Api refuses a POST, PUT, PATCH or DELETE without this header (CSRF defence, issue #15).
 * KEEP IN STEP with CsrfHeaderMiddleware in backend/SamSyncOrbit.Auth.
 */
export const CSRF_HEADER = { 'X-Requested-With': 'SamSync' } as const;

function buildHeaders(role: RoleName, contentType?: string): Record<string, string> {
  const headers: Record<string, string> = { ...CSRF_HEADER };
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
  throw new ApiError('Authentication required. Please sign in again.', 401);
}

const serverProblem = (status: number) => `The server had a problem (${status}). Try again in a moment.`;

async function parseErrorResponse(res: Response, fallbackMessage?: string): Promise<ApiError> {
  let parsed: Record<string, unknown> | undefined;
  try {
    parsed = (await res.json()) as Record<string, unknown>;
  } catch {
    parsed = undefined;
  }
  const msg =
    (typeof parsed?.error === 'string' && parsed.error) ||
    (typeof parsed?.message === 'string' && parsed.message) ||
    validationMessage(parsed) ||
    (res.status >= 500 ? serverProblem(res.status) : undefined) ||
    (typeof parsed?.title === 'string' && parsed.title) ||
    fallbackMessage ||
    `API error ${res.status}`;
  return new ApiError(msg, res.status, parsed);
}

/**
 * Turns an ASP.NET validation problem ({ title, errors: { Field: [messages] } }) into one readable
 * message, so the user sees which field is wrong instead of "One or more validation errors occurred."
 */
export function validationMessage(parsed: Record<string, unknown> | undefined): string | undefined {
  const errors = parsed?.errors;
  if (!errors || typeof errors !== 'object' || Array.isArray(errors)) return undefined;
  const messages = Object.values(errors as Record<string, unknown>)
    .flatMap((v) => (Array.isArray(v) ? v : [v]))
    .filter((m): m is string => typeof m === 'string' && m.trim() !== '');
  return messages.length > 0 ? Array.from(new Set(messages)).join(' ') : undefined;
}

function extractFilenameFromDisposition(disposition: string | null): string | undefined {
  if (!disposition) return undefined;
  const utf8Match = /filename\*=UTF-8''([^;]+)/i.exec(disposition);
  if (utf8Match?.[1]) {
    try {
      return decodeURIComponent(utf8Match[1]);
    } catch {
      return utf8Match[1];
    }
  }
  const plainMatch = /filename="?([^";]+)"?/i.exec(disposition);
  return plainMatch?.[1];
}

/** fetch with a time limit. Network failures come back as a readable ApiError with status 0. */
export async function fetchWithTimeout(
  input: string,
  init: RequestInit,
  timeoutMs = 10000
): Promise<Response> {
  const controller = new AbortController();
  const timeout = window.setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetch(input, {
      ...init,
      credentials: 'include',
      signal: controller.signal,
    });
    if (res.status >= 502 && res.status <= 504) void checkConnection();
    return res;
  } catch {
    void checkConnection();
    const slow = !init.method || init.method === 'GET'
      ? 'The server took too long to answer. Try again.'
      : 'The server took too long to answer. Check whether your change was saved before trying again.';
    throw new ApiError(
      controller.signal.aborted ? slow : "Couldn't reach the server. Check your connection and try again.",
      0
    );
  } finally {
    window.clearTimeout(timeout);
  }
}

/** Last answer per endpoint with its ETag, held in memory only so an unchanged list isn't downloaded again. */
export type EtagCache = Map<string, { tag: string; data: unknown }>;

export async function fetchWithFallback<T>(
  endpoint: string,
  role: RoleName,
  fallback: T,
  cache?: EtagCache
): Promise<ApiResult<T>> {
  try {
    const known = cache?.get(endpoint);
    const headers = buildHeaders(role);
    if (known) headers['If-None-Match'] = known.tag;
    const res = await fetchWithTimeout(`/api${endpoint}`, { headers });

    if (res.status === 401) {
      handleUnauthorized();
    }

    if (res.status === 304 && known) {
      return { data: known.data as T, fromApi: true };
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        throw await parseErrorResponse(res);
      }
      return { data: fallback, fromApi: false };
    }

    const data = (await res.json()) as T;
    const tag = cache && res.headers.get('ETag');
    if (tag) cache.set(endpoint, { tag, data });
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
      throw await parseErrorResponse(res, 'Forbidden for current role');
    }

    if (res.status === 409) {
      throw await parseErrorResponse(res, 'Conflict: resource is locked or modified');
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        throw await parseErrorResponse(res);
      }
      return { data: localFallback(), fromApi: false };
    }

    const data = (await res.json()) as TRes;
    return { data, fromApi: true };
  } catch (err) {
    if (
      (err instanceof ApiError && err.status !== 0) ||
      (err instanceof Error &&
        (err.message.includes('Forbidden') ||
          err.message.includes('Authentication required') ||
          !isLocalDevHost()))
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
      throw await parseErrorResponse(res, 'Forbidden for current role');
    }

    if (res.status === 409) {
      throw await parseErrorResponse(res, 'Conflict: resource is locked or modified');
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        throw await parseErrorResponse(res);
      }
      return { data: localFallback(), fromApi: false };
    }

    const data = (await res.json()) as TRes;
    return { data, fromApi: true };
  } catch (err) {
    if (
      (err instanceof ApiError && err.status !== 0) ||
      (err instanceof Error &&
        (err.message.includes('Forbidden') ||
          err.message.includes('Authentication required') ||
          !isLocalDevHost()))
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
      throw await parseErrorResponse(res, 'Forbidden for current role');
    }

    if (res.status === 409) {
      throw await parseErrorResponse(res, 'Conflict: resource is locked or modified');
    }

    if (!res.ok) {
      if (!isLocalDevHost()) {
        throw await parseErrorResponse(res);
      }
      return { data: localFallback(), fromApi: false };
    }

    if (res.status === 204) {
      return { data: localFallback(), fromApi: true };
    }

    const data = (await res.json()) as TRes;
    return { data, fromApi: true };
  } catch (err) {
    if (
      (err instanceof ApiError && err.status !== 0) ||
      (err instanceof Error &&
        (err.message.includes('Forbidden') ||
          err.message.includes('Authentication required') ||
          !isLocalDevHost()))
    ) {
      throw err;
    }
    return { data: localFallback(), fromApi: false };
  }
}

export async function apiJson<T>(
  endpoint: string,
  role: RoleName,
  options: { method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'; body?: unknown; timeoutMs?: number } = {}
): Promise<T> {
  const hasBody = options.body !== undefined;
  const res = await fetchWithTimeout(
    `/api${endpoint}`,
    {
      method: options.method ?? 'GET',
      headers: buildHeaders(role, hasBody ? 'application/json' : undefined),
      body: hasBody ? JSON.stringify(options.body) : undefined,
    },
    options.timeoutMs ?? 15000
  );

  if (res.status === 401) {
    handleUnauthorized();
  }

  if (res.status === 403) {
    throw await parseErrorResponse(res, 'Forbidden for current role');
  }

  if (!res.ok) {
    throw await parseErrorResponse(res);
  }

  if (res.status === 204) {
    return undefined as T;
  }

  return (await res.json()) as T;
}

export async function getBlob(
  endpoint: string,
  role: RoleName,
  timeoutMs = 65000
): Promise<{ blob: Blob; filename?: string }> {
  const res = await fetchWithTimeout(
    `/api${endpoint}`,
    {
      method: 'GET',
      headers: buildHeaders(role),
    },
    timeoutMs
  );

  if (res.status === 401) {
    handleUnauthorized();
  }

  if (res.status === 403) {
    throw await parseErrorResponse(res, 'Forbidden for current role');
  }

  if (!res.ok) {
    throw await parseErrorResponse(res);
  }

  const blob = await res.blob();
  const filename = extractFilenameFromDisposition(res.headers.get('Content-Disposition'));
  return { blob, filename };
}

export async function postBlob<TReq = unknown>(
  endpoint: string,
  role: RoleName,
  body?: TReq,
  timeoutMs = 65000
): Promise<{ blob: Blob; filename?: string }> {
  const hasBody = body !== undefined;
  const res = await fetchWithTimeout(
    `/api${endpoint}`,
    {
      method: 'POST',
      headers: buildHeaders(role, hasBody ? 'application/json' : undefined),
      body: hasBody ? JSON.stringify(body) : undefined,
    },
    timeoutMs
  );

  if (res.status === 401) {
    handleUnauthorized();
  }

  if (res.status === 403) {
    throw await parseErrorResponse(res, 'Forbidden for current role');
  }

  if (!res.ok) {
    throw await parseErrorResponse(res);
  }

  const blob = await res.blob();
  const filename = extractFilenameFromDisposition(res.headers.get('Content-Disposition'));
  return { blob, filename };
}
