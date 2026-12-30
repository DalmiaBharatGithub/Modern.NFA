/* global __APP_VERSION__ */
// Strongly-typed access to build-time environment settings (see /.env).
const env = import.meta.env;
const bool = (v, d = false) => (v === undefined || v === '' ? d : String(v).toLowerCase() === 'true');
const num = (v, d) => (Number.isFinite(Number(v)) && v !== '' ? Number(v) : d);

export const appConfig = Object.freeze({
  appTitle: env.VITE_APP_TITLE || 'Notes For Approval',
  shortTitle: env.VITE_APP_SHORT_TITLE || 'NFA',
  orgName: env.VITE_ORG_NAME || '',
  envLabel: env.VITE_ENV_LABEL || '',
  appVersion: (typeof __APP_VERSION__ !== 'undefined' ? __APP_VERSION__ : (env.VITE_APP_VERSION || '1.0.0')),
  /** true in the Android app (npm run build:app): only NFA Approval, Peer Review and SME Review. */
  mobileApp: env.VITE_APP_TARGET === 'android',
  useMockApi: bool(env.VITE_USE_MOCK_API, true),
  apiBaseUrl: env.VITE_API_BASE_URL || '/api',
  apiTimeoutMs: num(env.VITE_API_TIMEOUT_MS, 30000),
  idleTimeoutSeconds: num(env.VITE_IDLE_TIMEOUT_SECONDS, 600),
  idleWarningSeconds: num(env.VITE_IDLE_WARNING_SECONDS, 60),
  ldapDomainHint: env.VITE_LDAP_DOMAIN_HINT || '',
  // Firebase web push (public web-app settings from Firebase console > Project settings; not secrets).
  firebase: Object.freeze({
    apiKey: env.VITE_FIREBASE_API_KEY || '',
    projectId: env.VITE_FIREBASE_PROJECT_ID || '',
    messagingSenderId: env.VITE_FIREBASE_MESSAGING_SENDER_ID || '',
    appId: env.VITE_FIREBASE_APP_ID || '',
    vapidKey: env.VITE_FIREBASE_VAPID_KEY || '',
  }),
  azure: Object.freeze({
    clientId: env.VITE_AZURE_CLIENT_ID || '',
    tenantId: env.VITE_AZURE_TENANT_ID || '',
    authorityHost: env.VITE_AZURE_AUTHORITY_HOST || 'https://login.microsoftonline.com',
    redirectUri: env.VITE_AZURE_REDIRECT_URI || '/login',
    postLogoutRedirectUri: env.VITE_AZURE_POST_LOGOUT_REDIRECT_URI || '/login',
    apiScope: env.VITE_AZURE_API_SCOPE || '',
  }),
});

/** Azure app registration compiled into this build. When it is empty, the settings come from the API (/auth/sso/config). */
export const isAzureConfigured = () => Boolean(appConfig.azure.clientId && appConfig.azure.tenantId);
