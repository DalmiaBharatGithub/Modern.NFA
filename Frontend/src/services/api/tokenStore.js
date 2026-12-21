// In-memory access-token holder (never localStorage, to reduce XSS token theft).
// The refresh token lives in an HttpOnly, Secure, SameSite=Strict cookie issued by the API.
let accessToken = null;
let tokenProvider = null; // async () => string|null  (MSAL silent acquisition for SSO)

export const tokenStore = {
  get: () => accessToken,
  set: (t) => { accessToken = t || null; },
  clear: () => { accessToken = null; tokenProvider = null; },
  setProvider: (fn) => { tokenProvider = fn; },
  async resolve() {
    if (tokenProvider) {
      try { const t = await tokenProvider(); if (t) accessToken = t; } catch { /* fall back to cached */ }
    }
    return accessToken;
  },
};
