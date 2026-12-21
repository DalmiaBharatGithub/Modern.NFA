/* Service worker for NFA browser push (Firebase Cloud Messaging).
   The server sends data-only messages { title, body, link }, so no Firebase script is loaded here. */
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', (e) => e.waitUntil(self.clients.claim()));

self.addEventListener('push', (event) => {
  let payload = {};
  try { payload = event.data ? event.data.json() : {}; } catch { payload = {}; }
  const d = payload.data || payload.notification || payload;
  const title = d.title || 'Notes For Approval';
  event.waitUntil(self.registration.showNotification(title, {
    body: d.body || '',
    icon: 'assets/images/brand/dalmia-mark.png',
    tag: d.link || 'nfa',
    data: { link: d.link || '' },
  }));
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const target = new URL(event.notification.data?.link || '', self.registration.scope).href;
  event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((wins) => {
    for (const w of wins) {
      if (w.url.startsWith(self.registration.scope) && 'focus' in w) {
        return w.focus().then((c) => (c && 'navigate' in c ? c.navigate(target) : c));
      }
    }
    return self.clients.openWindow(target);
  }));
});
