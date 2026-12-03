import { RoleName } from '../types';

export interface ApiResult<T> {
  data: T;
  fromApi: boolean;
}

export async function fetchWithFallback<T>(
  endpoint: string,
  role: RoleName,
  fallback: T
): Promise<ApiResult<T>> {
  try {
    const controller = new AbortController();
    const timer = window.setTimeout(() => controller.abort(), 10000);

    const res = await fetch(`/api${endpoint}`, {
      headers: {
        'X-Dev-Role': role,
        'X-Dev-User': `${role.toLowerCase()}@softcat.com`,
      },
      signal: controller.signal,
    });
    window.clearTimeout(timer);

    if (!res.ok) {
      throw new Error(`HTTP ${res.status}`);
    }
    const json = (await res.json()) as T;
    return { data: json, fromApi: true };
  } catch {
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
    const controller = new AbortController();
    const timer = window.setTimeout(() => controller.abort(), 10000);

    const res = await fetch(`/api${endpoint}`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        'X-Dev-Role': role,
        'X-Dev-User': `${role.toLowerCase()}@softcat.com`,
      },
      body: JSON.stringify(body),
      signal: controller.signal,
    });
    window.clearTimeout(timer);

    if (res.status === 403) {
      throw new Error('Forbidden by server RBAC policy (403)');
    }
    if (!res.ok) {
      throw new Error(`HTTP ${res.status}`);
    }
    const json = (await res.json()) as TRes;
    return { data: json, fromApi: true };
  } catch (err) {
    if (err instanceof Error && err.message.includes('403')) {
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
    const controller = new AbortController();
    const timer = window.setTimeout(() => controller.abort(), 10000);

    const res = await fetch(`/api${endpoint}`, {
      method: 'PUT',
      headers: {
        'Content-Type': 'application/json',
        'X-Dev-Role': role,
        'X-Dev-User': `${role.toLowerCase()}@softcat.com`,
      },
      body: JSON.stringify(body),
      signal: controller.signal,
    });
    window.clearTimeout(timer);

    if (res.status === 403) {
      throw new Error('Forbidden by server RBAC policy (403)');
    }
    if (!res.ok) {
      throw new Error(`HTTP ${res.status}`);
    }
    const json = (await res.json()) as TRes;
    return { data: json, fromApi: true };
  } catch (err) {
    if (err instanceof Error && err.message.includes('403')) {
      throw err;
    }
    return { data: localFallback(), fromApi: false };
  }
}
