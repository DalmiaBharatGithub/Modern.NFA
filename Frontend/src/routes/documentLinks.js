import { ROUTES } from './routePaths';

// Screen of a document as the API reports it (ScreenResolver.ScreenOfDocumentSql) → page
const SCREEN_ROUTE = {
  capex: ROUTES.COMPOSE, opex: ROUTES.COMPOSE_OPEX, custom: ROUTES.COMPOSE_CUSTOM,
  packingbag: ROUTES.PACKING_BAG, fuelproc: ROUTES.FUEL, commercialservice: ROUTES.COMM_SERVICE, commercialrawmaterial: ROUTES.RAW_MATERIAL,
};
const query = (o) => new URLSearchParams(Object.entries(o).filter(([, v]) => v)).toString();

/** Document on the page it was created with. mode: 'view' | 'edit' */
export const documentLink = (documentNo, screen, mode = 'view') =>
  `${SCREEN_ROUTE[String(screen || '').toLowerCase()] || ROUTES.COMPOSE}?${query({ doc: documentNo, mode })}`;

/** One review. raised = the user asked for it and opens the answer. */
export const reviewLink = (documentNo, { sme, questionId, raised } = {}) =>
  `${sme ? ROUTES.SME_REVIEW : ROUTES.PEER_REVIEW}?${query({ doc: documentNo, q: questionId, raised: raised ? 1 : '' })}`;

export const approvalLink = (documentNo) => `${ROUTES.APPROVAL}?${query({ doc: documentNo })}`;

/** Unanswered reviews that wait for me; focus = the document to mark in the list. */
export const unansweredLink = (documentNo, { sme, questionId } = {}) =>
  `${sme ? ROUTES.SME_REVIEW : ROUTES.PEER_REVIEW}?${query({ status: 'unanswered', focus: `${documentNo}|${questionId || ''}` })}`;

/** What the user has to know, in words (event + target of the notification). */
export function noticeTitle(n) {
  if (n.target === 'PEER' || n.target === 'SME') return `${n.target === 'SME' ? 'SME' : 'Peer'} review ${n.raised ? 'answered' : 'requested'}`;
  return { SUBMITTED: 'Submitted', APPROVED: 'Approved', FINAL_APPROVED: 'Fully approved', REJECTED: 'Rejected', RETURNED: 'Returned', RESUBMITTED: 'Answered and re-submitted', REMINDER: 'Reminder', APPROVER_SWITCHED: 'Approver changed' }[n.event] || n.event;
}

/** Page a notification of the bell opens. */
export function notificationTarget(n) {
  // A review I have to answer: the Unanswered list. An answer to a review I asked for: that review.
  if ((n.target === 'PEER' || n.target === 'SME') && !n.raised) return unansweredLink(n.documentNo, { sme: n.target === 'SME', questionId: n.questionId });
  if (n.target === 'PEER' || n.target === 'SME') return reviewLink(n.documentNo, { sme: n.target === 'SME', questionId: n.questionId, raised: n.raised });
  if (n.target === 'APPROVAL') return approvalLink(n.documentNo);
  return documentLink(n.documentNo, n.screen, n.target === 'EDIT' ? 'edit' : 'view');
}
