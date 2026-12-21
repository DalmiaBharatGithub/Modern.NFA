import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import { demoUser } from '../mocks/mockDb';
import { ADMIN_USER_TYPE } from '../utils/constants';

const mock = appConfig.useMockApi;

export const authService = {
  /** LDAP / Active Directory login. The password is sent once over HTTPS and never stored. */
  async ldapLogin(username, password) {
    if (mock) {
      if (!username || !password) return fail(400, 'Please enter user name and password.');
      if (password.length < 4) return fail(401, 'Invalid user name or password.');
      return ok({ accessToken: 'mock-ldap-token', expiresIn: 3600, user: { ...demoUser, userName: titleCase(username.split('@')[0].replace(/[._]/g, ' ')) } }, 700);
    }
    return http.post(API.auth.ldapLogin, { username, password });
  },
  /** Exchanges the Azure (Entra ID) token for the NFA user profile & application token. */
  async ssoExchange(idToken, account) {
    if (mock) return ok({ accessToken: 'mock-sso-token', expiresIn: 3600, user: { ...demoUser, userName: account?.name || demoUser.userName, email: account?.username || demoUser.email } }, 500);
    return http.post(API.auth.ssoExchange, { idToken });
  },
  async logout() {
    if (mock) return ok(true, 100);
    try { await http.post(API.auth.logout); } catch { /* ignore – local session is cleared anyway */ }
    return true;
  },
  async me() {
    if (mock) return ok(demoUser, 100);
    return http.get(API.auth.me);
  },
  /** mstrSQL.getAuthorisation(userID, formID) */
  /** Menu form ids the user can open (hides MDM-only and not-granted menus). Mock: every form. */
  async forms() {
    if (mock) return ok(['mfgCapex', 'mfgOpex', 'packingBag', 'fuelproc', 'commercialService', 'CommercialRawMaterial', 'nfaApproval', 'mpReview', 'logs', 'mentuser', 'routing', 'masters'], 60);
    return http.get(API.auth.forms);
  },
  async permissions(formId) {
    if (mock) return ok({ formId, access: 1, create: 1, modify: 1, delete: 1, view: 1, userType: ADMIN_USER_TYPE }, 80);
    return http.get(API.auth.permissions(formId));
  },
};

function titleCase(s) { return s.replace(/\w\S*/g, (w) => w[0].toUpperCase() + w.slice(1).toLowerCase()); }
