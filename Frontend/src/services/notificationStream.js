import { appConfig } from '../config/appConfig';
import { API } from './api/apiEndpoints';
import { tokenStore } from './api/tokenStore';
import { notificationService } from './notificationService';

const POLL_MS = 30000;      // only while there is no live connection
const SILENT_MS = 50000;    // the server writes at least every 20 seconds
const MAX_WAIT_MS = 30000;

/** Splits server-sent events. push(text) returns the names of the complete events; comments (keep-alive) are ignored. */
export function eventReader() {
  let rest = '';
  return (text) => {
    const parts = (rest + text.replace(/\r/g, '')).split('\n\n');
    rest = parts.pop();
    return parts.map((p) => p.split('\n').find((l) => l.startsWith('event:'))?.slice(6).trim()).filter(Boolean);
  };
}

/**
 * Real-time signal of the bell: onChange() is called when an NFA of the user has a new activity, and after every new connection
 * (something may have happened in between). A browser cannot send the access token with EventSource, so the stream is read with fetch.
 * A hidden tab closes its connection; when it is shown again it connects and refreshes. Returns the function that ends it.
 */
export function listenForChanges(onChange) {
  if (appConfig.useMockApi) return () => {};
  let stopped = false; let control = null; let retry = null; let wait = 1000; let live = false;

  const poll = setInterval(() => { if (!live && !document.hidden) onChange(); }, POLL_MS);

  const connect = async () => {
    clearTimeout(retry);
    if (stopped || document.hidden || control) return;
    const mine = new AbortController(); control = mine;
    let watchdog = null;
    const alive = () => { clearTimeout(watchdog); watchdog = setTimeout(() => mine.abort(), SILENT_MS); };
    try {
      alive();
      const token = await tokenStore.resolve();
      const res = await fetch(`${appConfig.apiBaseUrl}${API.notifications.stream}`, { headers: { Accept: 'text/event-stream', Authorization: `Bearer ${token}` }, cache: 'no-store', credentials: 'include', signal: mine.signal });
      if (res.status === 401) await notificationService.unreadCount().catch(() => {});   // renews the access token (or ends the session)
      if (res.ok && res.body) {
        const reader = res.body.getReader(); const text = new TextDecoder(); const events = eventReader();
        for (;;) {
          const { value, done } = await reader.read();
          if (done) break;
          alive();
          if (events(text.decode(value, { stream: true })).length) { live = true; wait = 1000; onChange(); }
        }
      }
    } catch { /* closed by us, by a proxy, or no network */ }
    clearTimeout(watchdog);
    live = false;
    if (control === mine) control = null;
    if (!stopped && !document.hidden) { retry = setTimeout(connect, wait); wait = Math.min(wait * 2, MAX_WAIT_MS); }
  };

  const onVisible = () => {
    if (document.hidden) { control?.abort(); control = null; } else { wait = 1000; connect(); }
  };
  document.addEventListener('visibilitychange', onVisible);
  connect();
  return () => { stopped = true; clearInterval(poll); clearTimeout(retry); document.removeEventListener('visibilitychange', onVisible); control?.abort(); };
}

/** Open lists listen to this event and refresh themselves (NFA Approval). */
export const CHANGED_EVENT = 'nfa:changed';
