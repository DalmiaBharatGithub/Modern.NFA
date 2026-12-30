import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';

const mock = appConfig.useMockApi;

/** kind: 0 = peer, 1 = SME; raised: true = reviews I asked for. status: 9 = all, 1 = answered, 0 = unanswered, 2 = pre-closed (mpReview searchFunction_Review) */
export const peerReviewService = {
  mine: (status = 9, filters = {}) => (mock
    ? ok(db.peerReviews.filter((r) => r.kind === (filters.kind ?? r.kind) && !!r.raised === !!filters.raised && (!filters.questionId || r.questionId === Number(filters.questionId))
        && (Number(status) === 9 || r.taskStatus === Number(status))
        && (!filters.documentNo || r.documentNo.endsWith(filters.documentNo))
        && (!filters.proposal || r.proposal.toLowerCase().includes(filters.proposal.toLowerCase()))))
    : http.get(API.review.mine, { status, ...filters })),

  canReply: (documentNo, questionId) => {
    if (!mock) return http.get(API.review.canReply(documentNo, questionId));
    const r = db.peerReviews.find((x) => x.documentNo === documentNo && x.questionId === questionId);
    return ok({ allowed: r?.taskStatus === 0, reason: r?.taskStatus === 2 ? 'Review has been pre-closed.' : r?.taskStatus === 1 ? 'You have already replied to this review.' : '' });
  },

  reply: (documentNo, questionId, comment) => {
    if (!mock) return http.post(API.review.reply(documentNo, questionId), { comment });
    const r = db.peerReviews.find((x) => x.documentNo === documentNo && x.questionId === questionId);
    if (!r) return fail(404, 'Review not found.');
    if (r.taskStatus !== 0) return fail(409, 'This review is no longer open for comments.');
    Object.assign(r, { reviewerComment: comment, reviewedOn: new Date().toISOString(), taskStatus: 1 });
    return ok(true, 500);
  },
};
