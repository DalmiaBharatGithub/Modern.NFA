/* global __APP_BUILD__ */
// Detects a stale (cached) build and recovers from it.
//  1. Logs the build stamp so you can see in the console which build is running.
//  2. Unregisters any service worker other than Firebase messaging and empties Cache Storage
//     (left behind by older builds or other apps on the same host).
//  3. Fetches version.json bypassing every cache; if the server has a newer build than the one
//     running, reloads once (guarded so it can never loop).
const KEY = 'nfa.reloadedFor';
const PUSH_SW = 'firebase-messaging-sw.js';

export async function checkForStaleBuild() {
  const running = typeof __APP_BUILD__ !== 'undefined' ? __APP_BUILD__ : 'dev';
  // eslint-disable-next-line no-console
  console.info(`[NFA] build ${running}`);
  if (typeof window === 'undefined' || import.meta.env.DEV) return;

  try {
    if ('serviceWorker' in navigator) {
      const regs = await navigator.serviceWorker.getRegistrations();
      await Promise.all(regs
        .filter((r) => !(r.active?.scriptURL || r.installing?.scriptURL || r.waiting?.scriptURL || '').endsWith(PUSH_SW))
        .map((r) => r.unregister()));
    }
    if ('caches' in window) {
      const keys = await caches.keys();
      await Promise.all(keys.map((k) => caches.delete(k)));
    }
  } catch { /* best effort */ }

  try {
    const res = await fetch(`${import.meta.env.BASE_URL}version.json?t=${Date.now()}`, { cache: 'no-store' });
    if (!res.ok) return;
    const { build } = await res.json();
    if (build && build !== running) {
      let done = null;
      try { done = sessionStorage.getItem(KEY); } catch { /* storage blocked */ }
      if (done === build) return; // already tried once for this build
      try { sessionStorage.setItem(KEY, build); } catch { /* storage blocked */ }
      // eslint-disable-next-line no-console
      console.warn(`[NFA] running ${running} but server has ${build}; reloading.`);
      window.location.reload();
    }
  } catch { /* offline or not deployed with version.json */ }
}
