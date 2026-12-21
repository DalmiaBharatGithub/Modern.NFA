import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import { DOC_STATUS } from '../utils/constants';

const mock = appConfig.useMockApi;

export const dashboardService = {
  summary: () => (mock ? ok({
    pendingWithMe: db.approvalInbox.filter((x) => x.bucket === 'PENDING').length,
    myDrafts: db.documents.filter((x) => x.status === DOC_STATUS.DRAFT).length,
    underApproval: db.documents.filter((x) => x.status === DOC_STATUS.UNDER_APPROVAL).length,
    approvedThisFy: db.documents.filter((x) => x.status === DOC_STATUS.APPROVED).length,
    rejected: db.documents.filter((x) => x.status === DOC_STATUS.REJECTED).length,
    openPeerReviews: db.peerReviews.filter((x) => x.taskStatus === 0).length,
    approvedValueLacs: db.documents.filter((x) => x.status === DOC_STATUS.APPROVED).reduce((s, x) => s + x.cost, 0),
    avgApprovalDays: 6.4,
  }, 450) : http.get(API.dashboard.summary)),

  /** Site.Master getApprover_Pending – pending count per NFA type for the bell notification. */
  pendingByType: () => (mock ? ok(db.nfaTypes.map((t) => ({
    type: t.desc, count: db.approvalInbox.filter((x) => x.bucket === 'PENDING' && x.nfaTypeCode === t.code).length,
  }))) : http.get(API.dashboard.pendingByType)),

  /** Requirement 3 — consolidated pending actions (approval, return, peer review) for the signed-in user. */
  pendingTasks: () => (mock ? ok(db.approvalInbox.filter((x) => x.bucket === 'PENDING').map((x) => ({
    documentNo: x.documentNo, proposalText: x.title, currentStatus: 'Under Approval', requiredAction: 'Approve / Reject',
    receivedDate: x.receivedOn || x.createdOn, pendingDays: x.withYouDays || 0, kind: 'APPROVAL', refId: x.nfaId || 0,
  })), 400) : http.get(API.dashboard.pendingTasks)),

  recent: () => (mock ? ok([...db.documents].sort((a, b) => b.createdOn.localeCompare(a.createdOn)).slice(0, 6)) : http.get(API.dashboard.recent)),

  monthlyTrend: () => (mock ? ok(['Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'].map((m, i) => ({ month: m, submitted: [8, 11, 9, 14, 12, 7][i], approved: [6, 9, 8, 11, 10, 4][i] })))
    : http.get(API.dashboard.summary + '/trend')),
};
