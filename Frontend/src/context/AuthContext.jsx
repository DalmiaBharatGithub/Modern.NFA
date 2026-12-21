import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { authService } from '../services/authService';
import { tokenStore } from '../services/api/tokenStore';
import { pushService } from '../services/pushService';
import { appConfig } from '../config/appConfig';
import { msalInstance, loginRequest, ssoEnabled } from '../config/authConfig';
import { ADMIN_USER_TYPE } from '../utils/constants';

const AuthContext = createContext(null);
const PROFILE_KEY = 'nfa.profile'; // non-sensitive display profile only (never tokens/passwords)

export function AuthProvider({ children }) {
  const [user, setUser] = useState(null);
  const [method, setMethod] = useState(null); // 'LDAP' | 'SSO'
  const [initialising, setInitialising] = useState(true);
  const [ssoError, setSsoError] = useState('');

  const establish = useCallback((result, how) => {
    tokenStore.set(result.accessToken);
    setUser(result.user);
    setMethod(how);
    sessionStorage.setItem(PROFILE_KEY, JSON.stringify({ user: result.user, method: how }));
  }, []);

  // Restore session on page refresh + complete Azure redirect sign-in.
  useEffect(() => {
    (async () => {
      try {
        if (ssoEnabled) {
          await msalInstance.initialize();
          const redirect = await msalInstance.handleRedirectPromise();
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
      } finally {
        setInitialising(false);
      }
    })();
  }, [establish]);

  const loginLdap = useCallback(async (username, password) => {
    const res = await authService.ldapLogin(username.trim(), password);
    establish(res, 'LDAP');
    return res.user;
  }, [establish]);

  const loginSso = useCallback(async () => {
    setSsoError('');
    if (ssoEnabled) { await msalInstance.loginRedirect(loginRequest); return null; } // navigates away to Microsoft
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
    if (method === 'SSO' && ssoEnabled) await msalInstance.logoutRedirect({ account: msalInstance.getActiveAccount() });
    setMethod(null);
  }, [method]);

  useEffect(() => {
    const h = () => logout('Your session has expired. Please sign in again.');
    window.addEventListener('nfa:session-expired', h);
    return () => window.removeEventListener('nfa:session-expired', h);
  }, [logout]);

  const value = useMemo(() => ({
    user, method, initialising, ssoError, isAuthenticated: !!user,
    isAdmin: Number(user?.userType) === ADMIN_USER_TYPE,
    loginLdap, loginSso, logout,
  }), [user, method, initialising, ssoError, loginLdap, loginSso, logout]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export const useAuth = () => useContext(AuthContext);
