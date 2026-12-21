import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';

const cfg = appConfig.firebase;
const TOKEN_KEY = 'nfa.pushToken';
const SW_URL = `${import.meta.env.BASE_URL}firebase-messaging-sw.js`;

const configured = Boolean(cfg.apiKey && cfg.projectId && cfg.messagingSenderId && cfg.appId && cfg.vapidKey);
const browserSupported = () => typeof window !== 'undefined' && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;

/** Firebase is loaded on demand so it never weighs down the first page load. */
async function messagingInstance() {
  const [{ initializeApp, getApps }, { getMessaging }] = await Promise.all([import('firebase/app'), import('firebase/messaging')]);
  const app = getApps()[0] || initializeApp({ apiKey: cfg.apiKey, projectId: cfg.projectId, messagingSenderId: cfg.messagingSenderId, appId: cfg.appId });
  return getMessaging(app);
}

async function fetchToken() {
  const { getToken } = await import('firebase/messaging');
  const registration = await navigator.serviceWorker.register(SW_URL);
  await navigator.serviceWorker.ready;
  return getToken(await messagingInstance(), { vapidKey: cfg.vapidKey, serviceWorkerRegistration: registration });
}

/** Browser push (FCM). Everything is a no-op in demo/mock mode, when Firebase is not configured, or when the browser can't do push. */
export const pushService = {
  /** True when this build + browser can offer push notifications. */
  available: () => !appConfig.useMockApi && configured && browserSupported(),

  /** 'granted' | 'denied' | 'default' | 'unsupported' */
  permission: () => (browserSupported() ? Notification.permission : 'unsupported'),

  isEnabled: () => pushService.available() && Notification.permission === 'granted' && Boolean(localStorage.getItem(TOKEN_KEY)),

  /** Must be called from a click: asks permission, gets the FCM token and registers it for the signed-in user. */
  async enable() {
    if (!pushService.available()) throw new Error('Push notifications are not available in this browser or environment.');
    if (!(await http.get(API.push.status))) throw new Error('Push notifications are switched off on the server.');
    const permission = await Notification.requestPermission();
    if (permission !== 'granted') throw new Error('Notifications are blocked for this site. Allow them in the browser settings and try again.');
    const token = await fetchToken();
    if (!token) throw new Error('Could not get a push token. Please try again.');
    await http.post(API.push.register, { token });
    localStorage.setItem(TOKEN_KEY, token);
  },

  /** Re-registers silently after sign-in (token rotation, shared browser/other user). Never prompts. */
  async refresh() {
    if (!pushService.available() || Notification.permission !== 'granted' || !localStorage.getItem(TOKEN_KEY)) return;
    try {
      if (!(await http.get(API.push.status))) return;
      const token = await fetchToken();
      if (!token) return;
      await http.post(API.push.register, { token });
      localStorage.setItem(TOKEN_KEY, token);
    } catch { /* push is a convenience; never disturb the user */ }
  },

  /** On sign-out: stop this browser receiving the signed-out user's pushes (the opt-in is kept; the next sign-in re-registers it). */
  async detach() {
    const token = localStorage.getItem(TOKEN_KEY);
    if (!token || !pushService.available()) return;
    try { await http.post(API.push.unregister, { token }); } catch { /* ignore */ }
  },

  async disable() {
    const token = localStorage.getItem(TOKEN_KEY);
    localStorage.removeItem(TOKEN_KEY);
    if (!token) return;
    try { await http.post(API.push.unregister, { token }); } catch { /* token is cleaned up server-side when stale */ }
    try {
      const { deleteToken } = await import('firebase/messaging');
      await deleteToken(await messagingInstance());
    } catch { /* ignore */ }
  },
};
