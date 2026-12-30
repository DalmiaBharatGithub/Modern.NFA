import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { authService } from '../services/authService';
import { tokenStore } from '../services/api/tokenStore';
import { pushService } from '../services/pushService';
import { appConfig } from '../config/appConfig';
import { getMsal, isSsoReturn, loginRequest, ssoSettings } from '../config/authConfig';
import { nativeApp } from '../utils/nativeApp';
import { ADMIN_USER_TYPE } from '../utils/constants';

const AuthContext = createContext(null);
const PROFILE_KEY = 'nfa.profile'; // non-sensitive display profile only (never tokens/passwords)

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null);
  const [method, setMethod] = useState(null); // 'LDAP' | 'SSO'
  const [initialising, setInitialising] = useState(true);
  const [ssoError, setSsoError] = useState('');
  const [ssoEnabled, setSsoEnabled] = useState(null); // null = not known yet

  const establish = useCallback((result, how) => {
    tokenStore.set(result.accessToken);
    setUser(result.user);
    setMethod(how);
    sessionStorage.setItem(PROFILE_KEY, JSON.stringify({ user: result.user, method: how }));
  }, []);

  // Restore session on page refresh + complete Azure redirect sign-in.
  useEffect(() => {
    (async () => {
      const ssoReturn = !nativeApp.available && isSsoReturn();   // read first: MSAL removes the answer from the address
      try {
        if (nativeApp.available) {
          // Android closed the app while the browser was open: the sign-in is completed here.
          const signIn = nativeApp.takeSsoResult();
          if (signIn?.error) setSsoError(signIn.error);
          if (signIn?.idToken) { establish(await authService.ssoExchange(signIn.idToken), 'SSO'); return; }
        } else if (ssoReturn) {
          const msalInstance = await getMsal();
          const redirect = await msalInstance?.handleRedirectPromise();
          if (redirect?.account) {
            msalInstance.setActiveAccount(redirect.account);
            const res = await authService.ssoExchange(redirect.idToken, redirect.account);
            establish(res, 'SSO');
            return;
          }
        }
        const saved = JSON.parse(sessionStorage.getItem(PROFILE_KEY) || 'null');
        if (saved?.user) {
          if (appConfig.useMockApi) { tokenStore.set('mock-restored'); setUser(saved.user); setMethod(saved.method); }
          else { const me = await authService.me(); setUser(me); setMethod(saved.method); } // refresh cookie re-issues the token
        }
      } catch (e) {
        sessionStorage.removeItem(PROFILE_KEY);
        if (e?.errorCode) setSsoError('Single sign-on failed. Please try again or use domain login.');
        else if (ssoReturn || nativeApp.available) setSsoError(e?.message || 'Single sign-on failed.');   // for example: no active NFA user with this e-mail
      } finally {
        setInitialising(false);
      }
    })();
  }, [establish]);

  // Without a session the login page is shown: find out whether SSO can be offered.
  useEffect(() => {
    if (initialising || user) return;
    ssoSettings().then((s) => setSsoEnabled(!!s.enabled));
  }, [initialising, user]);

  const loginLdap = useCallback(async (username, password) => {
    const res = await authService.ldapLogin(username.trim(), password);
    establish(res, 'LDAP');
    return res.user;
  }, [establish]);

  const loginSso = useCallback(async () => {
    setSsoError('');
    const settings = await ssoSettings();
    if (settings.enabled && nativeApp.available) {
      const { idToken } = await nativeApp.signIn(settings);   // Microsoft page in the browser of the phone
      const signedIn = await authService.ssoExchange(idToken);
      establish(signedIn, 'SSO');
      return signedIn.user;
    }
    if (settings.enabled && !appConfig.mobileApp) {
      const msalInstance = await getMsal();
      try { await msalInstance.loginRedirect(loginRequest); } // navigates away to Microsoft
      catch (e) {
        if (e?.errorCode !== 'interaction_in_progress') throw e;
        // An earlier sign-in ended on the Microsoft page (error, Back button). Its mark in this tab would block every new one.
        sessionStorage.removeItem('msal.interaction.status');
        await msalInstance.loginRedirect(loginRequest);
      }
      return null;
    }
    if (!appConfig.useMockApi) throw new Error('Single sign-on is not configured for this environment. Please use domain login.');
    // Demo mode (mock data, no Azure app registration configured)
    const res = await authService.ssoExchange('demo', { name: 'Santosh Dash', username: 'santosh.dash@example.com' });
    establish(res, 'SSO');
    return res.user;
  }, [establish]);

  const logout = useCallback(async (reason) => {
    await pushService.detach();
    await authService.logout();
    tokenStore.clear();
    sessionStorage.removeItem(PROFILE_KEY);
    if (reason) sessionStorage.setItem('nfa.logoutReason', reason);
    setUser(null);
    setMethod(null);
    if (method === 'SSO' && !appConfig.mobileApp) {
      const msalInstance = await getMsal().catch(() => null);
      await msalInstance?.logoutRedirect({ account: msalInstance.getActiveAccount() });
    }
  }, [method]);

  useEffect(() => {
    const h = () => logout('Your session has expired. Please sign in again.');
    window.addEventListener('nfa:session-expired', h);
    return () => window.removeEventListener('nfa:session-expired', h);
  }, [logout]);

  const value = useMemo(() => ({
    user, method, initialising, ssoError, ssoEnabled, isAuthenticated: !!user,
    isAdmin: Number(user?.userType) === ADMIN_USER_TYPE,
    loginLdap, loginSso, logout,
  }), [user, method, initialising, ssoError, ssoEnabled, loginLdap, loginSso, logout]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export const useAuth = () => useContext(AuthContext);
