// Every URL is relative to <base href>, so the app works wherever IIS mounts it.

export class ApiError extends Error {
  status: number;
  errors: Record<string, string[]>;
  correlationId?: string;
  constructor(status: number, title: string, errors: Record<string, string[]> = {}, correlationId?: string) {
    super(title);
    this.status = status;
    this.errors = errors;
    this.correlationId = correlationId;
  }

  /** Field messages, or the title: what to show the user. */
  get text(): string {
    const fields = Object.values(this.errors).flat();
    return fields.length ? fields.join(' ') : this.message;
  }
}

let onUnauthorized: (() => void) | null = null;
let onForbidden: (() => void) | null = null;
/** 401 anywhere: the session is gone, so the shell shows the sign-in page. */
export const setUnauthorizedHandler = (fn: () => void) => { onUnauthorized = fn; };
/** 403 on loading a page: the shell shows the access-denied page. Refused actions show their message instead. */
export const setForbiddenHandler = (fn: () => void) => { onForbidden = fn; };

function xsrfToken(): string {
  const match = document.cookie.split('; ').find((c) => c.startsWith('XSRF-TOKEN='));
  return match ? decodeURIComponent(match.slice('XSRF-TOKEN='.length)) : '';
}

/**
 * Fetches a fresh anti-forgery token; called on start and after signing in or out.
 * The sign-in page asks for an anonymous token, which matches the (always anonymous) sign-in request.
 */
export async function refreshAntiforgery(purpose?: 'sign-in'): Promise<void> {
  await fetch(purpose ? `api/auth/antiforgery?purpose=${purpose}` : 'api/auth/antiforgery', { credentials: 'same-origin' });
}

async function send<T>(method: string, url: string, body?: BodyInit, json = true): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (body !== undefined && json) headers['Content-Type'] = 'application/json';
  if (method !== 'GET') headers['X-XSRF-TOKEN'] = xsrfToken();

  const res = await fetch(url, { method, headers, credentials: 'same-origin', body });

  if (res.status === 401 && !url.startsWith('api/auth/')) onUnauthorized?.();
  if (res.status === 403 && method === 'GET') onForbidden?.();
  if (res.status === 204) return undefined as T;

  const text = await res.text();
  let data: { title?: string; errors?: Record<string, string[]>; correlationId?: string } | undefined;
  try { data = text ? JSON.parse(text) : undefined; } catch { data = undefined; }
  if (!res.ok) {
    throw new ApiError(res.status, data?.title ?? res.statusText, data?.errors ?? {}, data?.correlationId);
  }
  return data as T;
}

export const api = {
  get: <T>(url: string) => send<T>('GET', url),
  post: <T>(url: string, body?: unknown) => send<T>('POST', url, JSON.stringify(body ?? {})),
  put: <T>(url: string, body?: unknown) => send<T>('PUT', url, JSON.stringify(body ?? {})),
  del: <T>(url: string) => send<T>('DELETE', url),
  /** Multipart upload of one file under the field name "file". */
  upload: <T>(url: string, file: File) => {
    const form = new FormData();
    form.append('file', file);
    return send<T>('POST', url, form, false);
  },
};

/** Builds a query string, skipping empty values. A list is sent as the key repeated, which ASP.NET binds to an array. */
export function qs(params: Record<string, string | number | readonly string[] | undefined | null>): string {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) {
    if (Array.isArray(v)) v.forEach((item) => p.append(k, item));
    else if (v !== undefined && v !== null && v !== '') p.set(k, String(v));
  }
  const s = p.toString();
  return s ? `?${s}` : '';
}
