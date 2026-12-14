import axios, { type AxiosRequestConfig, type InternalAxiosRequestConfig } from 'axios';

import { API_BASE_URL, REQUEST_TIMEOUT_MS } from '@/lib/config';
import { secureStorage } from '@/lib/secure-storage';
import { useSession } from '@/store/session';

import { adapt } from './dotnet';
import { ApiError, toApiError } from './errors';

/** The envelope the screens work with (built here from the plain JSON of the ASP.NET Core API). */
export interface ApiSuccess<T> {
  success: true;
  message: string | null;
  data: T;
}

/** A paginator inside `data` arrives as {items, meta}. */
export interface Paginated<T> {
  items: T[];
  meta: { current_page: number; per_page: number; total: number | null; last_page: number | null };
}

declare module 'axios' {
  interface AxiosRequestConfig {
    /** Do not attach the Bearer token and never try a token refresh (login, OTP, public flows). */
    skipAuth?: boolean;
    _retried?: boolean;
  }
}

export const http = axios.create({
  baseURL: API_BASE_URL,
  timeout: REQUEST_TIMEOUT_MS,
  headers: { Accept: 'application/json' },
});

// ------------------------------------------------------------------ request: Bearer token
http.interceptors.request.use((config: InternalAxiosRequestConfig) => {
  if (!config.skipAuth) {
    const { accessToken } = useSession.getState();

    if (accessToken) {
      config.headers.Authorization = `Bearer ${accessToken}`;
    }
  }

  return config;
});

// ------------------------------------------------------------------ response: refresh on 401, normalise errors
let refreshing: Promise<boolean> | null = null;

/**
 * Exchanges the refresh token for a new pair (POST {api}[/admin]/auth/refresh with {refreshToken}). Resolves with
 * `persistent: false` — the ASP.NET Core API has no long-lived "stay signed in" session, so the argument is ignored — or
 * with null when the exchange failed.
 */
async function exchangeRefreshToken(_persistent?: boolean): Promise<{ persistent: boolean } | null> {
  const { area, refreshToken } = useSession.getState();

  if (!area || !refreshToken) {
    return null;
  }

  try {
    const response = await axios.post<{ accessToken: string; refreshToken: string }>(
      `${API_BASE_URL}${area === 'admin' ? '/admin' : ''}/auth/refresh`,
      { refreshToken },
      { headers: { Accept: 'application/json' }, timeout: REQUEST_TIMEOUT_MS },
    );

    const { accessToken, refreshToken: next } = response.data;

    await secureStorage.saveTokens(accessToken, next);
    useSession.getState().setTokens(accessToken, next);

    return { persistent: false };
  } catch {
    return null;
  }
}

/** One refresh at a time: concurrent 401s wait for the same renewal. */
async function renewSession(): Promise<boolean> {
  return (await exchangeRefreshToken()) !== null;
}

/**
 * Turns the long-lived "stay signed in" session on or off on the server (the refresh token is exchanged, so it waits for
 * any refresh already running). Resolves with whether the server session is now long-lived — false when the server does
 * not offer it — or null when the request failed.
 */
export async function setPersistentSession(enabled: boolean): Promise<boolean | null> {
  while (refreshing) {
    await refreshing;
  }

  const outcome: { value: { persistent: boolean } | null } = { value: null };

  refreshing = exchangeRefreshToken(enabled)
    .then((result) => {
      outcome.value = result;

      return result !== null;
    })
    .finally(() => {
      refreshing = null;
    });

  await refreshing;

  return outcome.value === null ? null : outcome.value.persistent;
}

/** Ends the session everywhere: memory, secure storage, and (through the route guard) back to the login screen. */
export async function endSession(reason: string | null = null): Promise<void> {
  await secureStorage.clearSession();
  useSession.getState().markUnauthenticated(reason);
}

http.interceptors.response.use(
  (response) => response,
  async (error: unknown) => {
    const original = axios.isAxiosError(error) ? (error.config as InternalAxiosRequestConfig | undefined) : undefined;

    if (axios.isAxiosError(error) && error.response?.status === 401 && original && !original.skipAuth && !original._retried) {
      original._retried = true;
      refreshing ??= renewSession().finally(() => {
        refreshing = null;
      });

      if (await refreshing) {
        original.headers.Authorization = `Bearer ${useSession.getState().accessToken}`;

        return http.request(original);
      }

      await endSession('Your session has expired. Please log in again.');
    }

    // The account or its company database became unavailable: the session cannot continue.
    if (axios.isAxiosError(error) && error.response && [403, 503].includes(error.response.status)) {
      const body = error.response.data as { code?: string; message?: string } | undefined;

      if (body?.code === 'ACCOUNT_LOCKED' || body?.code === 'TENANT_UNAVAILABLE' || body?.code === 'ADMIN_ACCESS_DENIED') {
        await endSession(body.message ?? null);
      }
    }

    return Promise.reject(toApiError(error));
  },
);

// ------------------------------------------------------------------ typed helpers (return the envelope)
type Params = Record<string, unknown> | undefined;
type UploadFile = { uri: string; name: string; type: string };

/**
 * The screens were written for the Laravel envelope ({success, message, data}). The ASP.NET Core API answers plain JSON, so
 * every call goes through `adapt` (src/api/dotnet.ts), which calls the matching .NET endpoint and hands back the data in the
 * shape the screens expect. A path that has no adapter (a feature the .NET API does not have yet) is sent as it is.
 */
function envelope<T>(data: unknown, message?: string | null): ApiSuccess<T> {
  const said = message ?? (typeof data === 'object' && data !== null && 'message' in data && typeof (data as { message: unknown }).message === 'string' ? (data as { message: string }).message : null);

  return { success: true, message: said, data: data as T };
}

async function call<T>(method: 'GET' | 'POST' | 'PUT' | 'DELETE', url: string, params: Params, body: unknown, config?: AxiosRequestConfig): Promise<ApiSuccess<T>> {
  const adapted = await adapt(http, { method, path: url, params, body });

  if (adapted) {
    return envelope<T>(adapted.data, adapted.message);
  }

  const response = await http.request({ method, url, params: method === 'GET' ? params : undefined, data: body, ...config });

  return envelope<T>(response.data);
}

export const api = {
  async get<T>(url: string, params?: Params, config?: AxiosRequestConfig): Promise<ApiSuccess<T>> {
    return call<T>('GET', url, params, undefined, config);
  },
  async post<T>(url: string, body?: unknown, config?: AxiosRequestConfig): Promise<ApiSuccess<T>> {
    return call<T>('POST', url, undefined, body, config);
  },
  async put<T>(url: string, body?: unknown, config?: AxiosRequestConfig): Promise<ApiSuccess<T>> {
    return call<T>('PUT', url, undefined, body, config);
  },
  async delete<T>(url: string, body?: unknown, config?: AxiosRequestConfig): Promise<ApiSuccess<T>> {
    return call<T>('DELETE', url, undefined, body, config);
  },
  /** Multipart upload; `file` is a picked document or image. */
  async upload<T>(
    url: string,
    file: UploadFile,
    fields: Record<string, string | number | boolean | undefined> = {},
    fileField = 'file',
  ): Promise<ApiSuccess<T>> {
    const adapted = await adapt(http, { method: 'POST', path: url, file, fields, fileField });

    if (adapted) {
      return envelope<T>(adapted.data, adapted.message);
    }

    const form = new FormData();
    form.append(fileField, { uri: file.uri, name: file.name, type: file.type } as unknown as Blob);

    for (const [key, value] of Object.entries(fields)) {
      if (value !== undefined) {
        form.append(key, String(value));
      }
    }

    return envelope<T>((await http.post(url, form, { headers: { 'Content-Type': 'multipart/form-data' } })).data);
  },
};

export { ApiError };
