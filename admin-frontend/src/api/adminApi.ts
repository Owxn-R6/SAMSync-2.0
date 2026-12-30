import { checkConnection } from './connection';

export class ApiError extends Error {
  status: number;
  // The JSON the server answered with, e.g. the customer a 409 clashed with
  body?: Record<string, unknown>;
  constructor(status: number, message: string, body?: Record<string, unknown>) {
    super(message);
    this.status = status;
    this.body = body;
  }
}

// Admin.Api refuses a POST, PUT, PATCH or DELETE without this. KEEP IN STEP with its CsrfHeaderMiddleware.
const CSRF_HEADER = { 'X-Requested-With': 'SamSync' };

const serverProblem = (status: number) => `The server had a problem (${status}). Try again in a moment.`;

// Issue #29: network failures come back as a readable ApiError with status 0, and an expired session says so
async function send(path: string, init: RequestInit): Promise<Response> {
  const isRead = !init.method;
  let res: Response;
  try {
    // Only reads get a time limit: a slow sync or document run must not be cut off
    res = await fetch(path, isRead ? { ...init, signal: AbortSignal.timeout(60_000) } : init);
  } catch {
    void checkConnection();
    throw new ApiError(0, "Couldn't reach the server. Check your connection and try again.");
  }
  if (res.status >= 502 && res.status <= 504) void checkConnection();
  if (res.status === 401 && !path.startsWith('/api/auth/')) window.dispatchEvent(new CustomEvent('samsync:unauthorized'));
  return res;
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const isFormData = typeof FormData !== 'undefined' && init?.body instanceof FormData;
  const res = await send(path, {
    credentials: 'include',
    ...init,
    headers: {
      ...CSRF_HEADER,
      ...(init?.body && !isFormData ? { 'Content-Type': 'application/json' } : {}),
      ...init?.headers,
    },
  });

  if (res.status === 204) {
    return undefined as T;
  }

  const text = await res.text();
  let data: Record<string, unknown> | undefined;
  if (text) {
    try {
      data = JSON.parse(text) as Record<string, unknown>;
    } catch {
      // Non-JSON response
    }
  }

  if (!res.ok) {
    const msg =
      (typeof data?.error === 'string' && data.error) ||
      (typeof data?.message === 'string' && data.message) ||
      (res.status >= 500 ? serverProblem(res.status) : `Request failed (${res.status})`);
    throw new ApiError(res.status, msg, data);
  }

  return (data ?? {}) as T;
}

async function requestBlob(path: string, init?: RequestInit): Promise<Blob> {
  const res = await send(path, {
    credentials: 'include',
    ...init,
    headers: {
      ...CSRF_HEADER,
      ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
      ...init?.headers,
    },
  });

  if (!res.ok) {
    const text = await res.text();
    let msg = res.status >= 500 ? serverProblem(res.status) : `Request failed (${res.status})`;
    if (text) {
      try {
        const data = JSON.parse(text) as Record<string, unknown>;
        msg =
          (typeof data?.error === 'string' && data.error) ||
          (typeof data?.message === 'string' && data.message) ||
          msg;
      } catch {
        // Non-JSON error body
      }
    }
    throw new ApiError(res.status, msg);
  }

  return res.blob();
}

export const adminApi = {
  get: <T>(path: string) => request<T>(path),
  post: <T>(path: string, body?: unknown) =>
    request<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) }),
  put: <T>(path: string, body: unknown) =>
    request<T>(path, { method: 'PUT', body: JSON.stringify(body) }),
  del: <T>(path: string, body?: unknown) =>
    request<T>(path, { method: 'DELETE', body: body === undefined ? undefined : JSON.stringify(body) }),
  postFormData: <T>(path: string, formData: FormData) =>
    request<T>(path, { method: 'POST', body: formData }),
  getBlob: (path: string) => requestBlob(path),
  postBlob: (path: string, body?: unknown) =>
    requestBlob(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) }),
};
