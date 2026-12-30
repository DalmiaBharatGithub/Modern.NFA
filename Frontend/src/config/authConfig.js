import { appConfig, isAzureConfigured } from './appConfig';
import { http } from '../services/api/httpClient';
import { API } from '../services/api/apiEndpoints';

const abs = (p) => (p.startsWith('http') ? p : window.location.origin + p);
const OFF = Object.freeze({ enabled: false });

let settings = null;
/**
 * Microsoft Entra ID settings: from this build (VITE_AZURE_*), else from the API, so that one server setting (AzureAd) switches
 * single sign-on on for the website and the Android app. A failed request is not remembered; the next call asks again.
 */
export function ssoSettings() {
  if (settings) return settings;
  if (appConfig.useMockApi) return Promise.resolve(OFF);
  settings = isAzureConfigured() && !appConfig.mobileApp
    ? Promise.resolve({ enabled: true, clientId: appConfig.azure.clientId, tenantId: appConfig.azure.tenantId, authority: `${appConfig.azure.authorityHost}/${appConfig.azure.tenantId}` })
    : http.get(API.auth.ssoConfig).then((s) => s || OFF).catch(() => { settings = null; return OFF; });
  return settings;
}

let msal = null;
/** MSAL for the website, loaded only when single sign-on is used. Returns null when SSO is not configured. The Android app signs in through the system browser. */
export async function getMsal() {
  const s = await ssoSettings();
  if (!s.enabled || appConfig.mobileApp) return null;
  msal = msal || (async () => {
    const { PublicClientApplication, LogLevel } = await import('@azure/msal-browser');
    const instance = new PublicClientApplication({
      auth: {
        clientId: s.clientId,
        authority: s.authority,
        redirectUri: abs(appConfig.azure.redirectUri),
        postLogoutRedirectUri: abs(appConfig.azure.postLogoutRedirectUri),
        navigateToLoginRequestUrl: false,
      },
      // sessionStorage: tokens are discarded when the browser tab closes (safer on shared PCs).
      cache: { cacheLocation: 'sessionStorage', storeAuthStateInCookie: false },
      system: {
        loggerOptions: {
          piiLoggingEnabled: false,
          logLevel: LogLevel.Warning,
          loggerCallback: (level, message, containsPii) => { if (!containsPii && level === LogLevel.Error) console.error(message); },
        },
      },
    });
    await instance.initialize();
    return instance;
  })().catch((e) => { msal = null; throw e; });
  return msal;
}

/** The page was opened by Microsoft with the answer of a sign-in. */
export const isSsoReturn = () => /[#?&](code|error)=/.test(window.location.hash + window.location.search) && /[#&?]state=/.test(window.location.hash + window.location.search);

export const loginRequest = {
  scopes: ['openid', 'profile', 'email', ...(appConfig.azure.apiScope ? [appConfig.azure.apiScope] : [])],
  prompt: 'select_account',
};
