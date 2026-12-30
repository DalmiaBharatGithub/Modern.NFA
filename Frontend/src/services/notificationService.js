import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';

const mock = appConfig.useMockApi;

// Small in-memory read set so the demo (mock) mode behaves like the real per-user read tracking.
const readIds = new Set();
const TARGETS = ['APPROVAL', 'PEER', 'SME', 'VIEW'];
const demoFeed = () => (db.documents || []).slice(0, 4).map((d, i) => ({
  id: i + 1, documentNo: i === 1 || i === 2 ? db.peerReviews[i === 1 ? 0 : 3].documentNo : d.documentNo, proposalText: d.title, event: 'Submitted',
  description: `${d.title} was forwarded for approval`, performedBy: d.owner || 'System',
  date: (d.createdOn || '').replace('T', ' ').slice(0, 19), status: 'Under Approval', read: readIds.has(i + 1),
  target: TARGETS[i], screen: 'capex', questionId: i === 1 ? 1 : i === 2 ? 3 : 0, raised: false,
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
