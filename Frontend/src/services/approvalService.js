import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import { DOC_STATUS } from '../utils/constants';

const mock = appConfig.useMockApi;
const find = (nfaId) => db.approvalInbox.find((x) => x.nfaId === Number(nfaId));

const move = (nfaId, bucket, status) => {
  const row = find(nfaId);
  if (!row) return fail(404, 'NFA not found.');
  if (row.bucket !== 'PENDING') return fail(409, 'This NFA has already been actioned.');
  row.bucket = bucket; row.status = status;
  return ok({ nfaId, bucket }, 600);
};

export const approvalService = {
  /** getDoc_Approvals(bucket, filters...) */
  search: (filters) => {
    if (!mock) return http.get(API.approval.search, filters);
    const f = filters || {};
    return ok(db.approvalInbox.filter((x) =>
      (!f.bucket || f.bucket === 'SEARCH' || x.bucket === f.bucket)
      && (!f.financialYear || x.financialYear === f.financialYear)
      && (!f.month || new Date(x.createdOn).getMonth() + 1 === Number(f.month))
      && (!f.nfaType || x.nfaTypeCode === Number(f.nfaType))
      && (!f.documentType || x.docType === Number(f.documentType))
      && (!f.operatingUnit || x.ouCode === Number(f.operatingUnit))
      && (!f.department || x.deptCode === Number(f.department))
      && (!f.documentNo || x.documentNo.endsWith(f.documentNo))
      && (!f.proposal || x.title.toLowerCase().includes(f.proposal.toLowerCase()))));
  },
  /** Ids of the buttons the user may use on the cards (nfaApproval-approve, …). The API checks every action again. */
  buttons: () => (mock ? ok(['approve', 'reapprove', 'forward', 'return', 'reject', 'review', 'activity', 'clarification', 'files', 'collaboration', 'sme', 'tsm'].map((b) => `nfaApproval-${b}`), 80) : http.get(API.approval.buttons)),
  returnUsers: (nfaId) => (mock
    ? ok([{ value: 1001, label: 'SANTOSH DASH (Initiator)' }, { value: 1002, label: 'ANITA RAO (Level 1)' }])
    : http.get(API.approval.returnUsers(nfaId))),
  approve: (nfaId, body) => (mock ? move(nfaId, 'APPROVED', DOC_STATUS.APPROVED) : http.post(API.approval.approve(nfaId), body)),
  /** Returned to me: { documentNo, replyText, resubmitToId, ...changed form fields }. */
  reApprove: (nfaId, body) => (mock ? move(nfaId, 'APPROVED', DOC_STATUS.APPROVED) : http.post(API.approval.reApprove(nfaId), body)),
  return: (nfaId, body) => (mock ? move(nfaId, 'RETURNED', DOC_STATUS.RETURNED) : http.post(API.approval.return(nfaId), body)),
  reject: (nfaId, body) => (mock ? move(nfaId, 'REJECTED', DOC_STATUS.REJECTED) : http.post(API.approval.reject(nfaId), body)),
  forwardCandidates: (params) => (mock ? ok(db.customApproverCandidates) : http.get(API.approval.forwardCandidates, params)),
  forward: (nfaId, approvers) => (mock ? ok(true, 500) : http.post(API.approval.forward(nfaId), { approvers })),
  collaborators: (params) => (mock ? ok(db.users.filter((u) => u.id !== 1001).map((u) => ({ value: u.id, label: u.name.toUpperCase() }))) : http.get(API.approval.collaborators, params)),
  collaborate: (body) => (mock ? ok('Collaboration request sent successfully.', 500) : http.post(API.approval.collaborate, body)),
  vendorAddress: (documentNo) => (mock
    ? ok({ vendor: 'Sri Lakshmi Traders', address1: '12, Industrial Estate', address2: 'Phase II', city: 'Trichy', district: 'Tiruchirappalli', state: 'Tamil Nadu', pincode: '620015', email: '', mobile: '' })
    : http.get(API.approval.vendorAddress(documentNo))),
  updateVendorAddress: (documentNo, body) => (mock ? ok('Dealer address updated successfully.', 500) : http.put(API.approval.vendorAddress(documentNo), body)),
};
