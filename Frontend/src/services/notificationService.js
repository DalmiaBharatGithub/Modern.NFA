import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';

const mock = appConfig.useMockApi;

// Small in-memory read set so the demo (mock) mode behaves like the real per-user read tracking.
const readIds = new Set();
const demoFeed = () => (db.documents || []).slice(0, 6).map((d, i) => ({
  id: i + 1, documentNo: d.documentNo, proposalText: d.title, event: 'Submitted',
  description: `${d.title} was forwarded for approval`, performedBy: d.owner || 'System',
  date: (d.createdOn || '').replace('T', ' ').slice(0, 19), status: 'Under Approval', read: readIds.has(i + 1),
}));

/** Requirement 5 — notification bell feed (recent activities, per-user read/unread). */
export const notificationService = {
  feed: (take = 30, unreadOnly = true) => (mock
    ? ok(demoFeed().filter((n) => !unreadOnly || !n.read).slice(0, take), 300)
    : http.get(API.notifications.feed, { take, unreadOnly })),

  unreadCount: () => (mock ? ok(demoFeed().filter((n) => !n.read).length, 200) : http.get(API.notifications.unreadCount)),

  markRead: (ids) => { if (mock) { (ids || []).forEach((i) => readIds.add(i)); return ok(true, 100); } return http.post(API.notifications.read, { ids, all: false }); },

  markAllRead: () => { if (mock) { demoFeed().forEach((n) => readIds.add(n.id)); return ok(true, 100); } return http.post(API.notifications.read, { all: true }); },
};
