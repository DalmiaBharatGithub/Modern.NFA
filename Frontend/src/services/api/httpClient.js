import axios from 'axios';
import { appConfig } from '../../config/appConfig';
import { ApiError, friendlyMessage } from './ApiError';
import { tokenStore } from './tokenStore';

const newCorrelationId = () =>
  (globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`);

/** Shared Axios instance. Every service uses this – never call axios directly from a component. */
export const httpClient = axios.create({
  baseURL: appConfig.apiBaseUrl,
  timeout: appConfig.apiTimeoutMs,
  withCredentials: true, // send HttpOnly refresh cookie
  headers: { Accept: 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
});

httpClient.interceptors.request.use(async (config) => {
  const token = await tokenStore.resolve();
  if (token) config.headers.Authorization = `Bearer ${token}`;
  config.headers['X-Correlation-ID'] = newCorrelationId();
  return config;
});

// IIS with WebDAV and some proxies refuse PUT and DELETE (405 / 501). The API accepts them as POST with this header (MethodOverrideMiddleware).
const OVERRIDE = 'X-HTTP-Method-Override';
const OVERRIDABLE = ['put', 'delete', 'patch'];
let overrideMethods = false;   // set after the first refusal, until the page is loaded again
const asPost = (config) => { config.headers[OVERRIDE] = String(config.method).toUpperCase(); config.method = 'post'; return config; };
httpClient.interceptors.request.use((config) => (overrideMethods && OVERRIDABLE.includes(String(config.method).toLowerCase()) ? asPost(config) : config));

let refreshing = null;
// 401 from these calls means "wrong credentials / no session" – never try a refresh for them.
const NO_REFRESH = ['/auth/ldap/login', '/auth/sso/exchange', '/auth/refresh', '/auth/logout'];

httpClient.interceptors.response.use(
  // Unwrap the standard envelope { success, statusCode, message, data, errors, timestamp, correlationId }
  (response) => {
    const body = response.data;
    if (body && typeof body === 'object' && 'success' in body && 'data' in body) {
      if (!body.success) {
        throw new ApiError({ status: body.statusCode, message: body.message || friendlyMessage(body.statusCode), errors: body.errors, correlationId: body.correlationId });
      }
      return { data: body.data, message: body.message, correlationId: body.correlationId };
    }
    return { data: body, message: '', correlationId: response.headers['x-correlation-id'] };
  },
  async (error) => {
    const original = error.config || {};
    const status = error.response?.status ?? 0;
    const body = error.response?.data;

    if ([405, 501].includes(status) && !body?.message && OVERRIDABLE.includes(String(original.method).toLowerCase())) {
      overrideMethods = true;
      return httpClient(asPost(original));   // the request was refused before the API saw it, so nothing is done twice
    }

    // One silent refresh attempt on 401: the HttpOnly refresh cookie (LDAP and SSO sessions) re-issues the API JWT.
    if (status === 401 && !original._retried && !NO_REFRESH.some((u) => String(original.url).includes(u))) {
      original._retried = true;
      try {
        refreshing = refreshing || httpClient.post('/auth/refresh').finally(() => { refreshing = null; });
        const { data } = await refreshing;
        if (data?.accessToken) { tokenStore.set(data.accessToken); return httpClient(original); }
      } catch { /* fall through */ }
      window.dispatchEvent(new CustomEvent('nfa:session-expired'));
    }

    throw new ApiError({
      status,
      message: (body && body.message) || (error.code === 'ECONNABORTED' ? 'The request timed out. Please try again.' : friendlyMessage(status)),
      errors: body?.errors ?? null,
      correlationId: body?.correlationId ?? error.response?.headers?.['x-correlation-id'] ?? null,
    });
  },
);

/** Thin helpers returning only `data` */
export const http = {
  get: (url, params, config) => httpClient.get(url, { params, ...config }).then((r) => r.data),
  post: (url, body, config) => httpClient.post(url, body, config).then((r) => r.data),
  put: (url, body, config) => httpClient.put(url, body, config).then((r) => r.data),
  patch: (url, body, config) => httpClient.patch(url, body, config).then((r) => r.data),
  delete: (url, config) => httpClient.delete(url, config).then((r) => r.data),
  upload: (url, formData, onProgress) => httpClient.post(url, formData, {
    headers: { 'Content-Type': 'multipart/form-data' },
    onUploadProgress: (e) => onProgress?.(e.total ? Math.round((e.loaded * 100) / e.total) : 0),
  }).then((r) => r.data),
  download: (url) => httpClient.get(url, { responseType: 'blob' }).then((r) => r.data),
};
