import { PublicClientApplication, LogLevel } from '@azure/msal-browser';
import { appConfig, isAzureConfigured } from './appConfig';

const abs = (p) => (p.startsWith('http') ? p : window.location.origin + p);

/** MSAL configuration for Microsoft Entra ID (Azure AD) single sign-on. */
export const msalConfig = {
  auth: {
    clientId: appConfig.azure.clientId || '00000000-0000-0000-0000-000000000000',
    authority: `${appConfig.azure.authorityHost}/${appConfig.azure.tenantId || 'common'}`,
    redirectUri: abs(appConfig.azure.redirectUri),
    postLogoutRedirectUri: abs(appConfig.azure.postLogoutRedirectUri),
    navigateToLoginRequestUrl: false,
  },
  cache: {
    // sessionStorage: tokens are discarded when the browser tab closes (safer on shared PCs).
    cacheLocation: 'sessionStorage',
    storeAuthStateInCookie: false,
  },
  system: {
    loggerOptions: {
      piiLoggingEnabled: false,
      logLevel: LogLevel.Warning,
      loggerCallback: (level, message, containsPii) => {
        if (containsPii) return;
        if (level === LogLevel.Error) console.error(message);
      },
    },
  },
};

export const loginRequest = {
  scopes: ['openid', 'profile', 'email', ...(appConfig.azure.apiScope ? [appConfig.azure.apiScope] : [])],
  prompt: 'select_account',
};

export const apiTokenRequest = { scopes: appConfig.azure.apiScope ? [appConfig.azure.apiScope] : ['openid'] };

export const msalInstance = new PublicClientApplication(msalConfig);
export const ssoEnabled = isAzureConfigured();
