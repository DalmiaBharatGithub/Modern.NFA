import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import { DOC_STATUS } from '../utils/constants';
import { currentFinancialYear } from '../utils/formatters';

const mock = appConfig.useMockApi;
let counter = 500;

export const nfaService = {
  /** My NFA side list (docGrid). screen = legacy form id, e.g. 'F1311461518131' or 'packingBag'; nfaType 1 = CAPEX, 2 = OPEX on the General NFA screen; custom = Custom NFA only. */
  myDocuments: (screen, nfaType, custom = false) => (mock
    ? ok(db.documents.filter((x) => x.screen === screen && (custom ? db.isCustomType(x.docType) : (!nfaType || x.nfaTypeCode === nfaType) && !db.isCustomType(x.docType))))
    : http.get(API.nfa.myDocuments, nfaType ? { screen, nfaType, custom } : { screen })),

  details: (documentNo) => {
    if (!mock) return http.get(API.nfa.details(documentNo));
    const doc = db.documents.find((x) => x.documentNo === documentNo);
    return doc ? ok({ ...doc, form: doc.form || sampleForm(doc) }) : fail(404, 'NFA not found.');
  },

  /** Draft save: create (no documentNo) or update. Returns { documentNo, status }. */
  saveDraft: async (payload) => {
    if (!mock) return payload.documentNo ? http.put(API.nfa.update(payload.documentNo), payload) : http.post(API.nfa.create, payload);
    let doc = payload.documentNo && db.documents.find((x) => x.documentNo === payload.documentNo);
    if (!doc) {
      const t = db.documentTypes.find((x) => x.code === Number(payload.docType)) || db.documentTypes[0];
      doc = {
        documentNo: `NFA/${t.group === 3 ? 'COM' : 'GEN'}/${currentFinancialYear()}/${String(++counter).padStart(5, '0')}`,
        nfaId: 8000 + counter, docType: t.code, docTypeName: t.desc, nfaTypeCode: t.group, status: DOC_STATUS.DRAFT, returnStatus: 0,
        createdOn: new Date().toISOString(), owner: 'SANTOSH DASH', screen: payload.screen, financialYear: currentFinancialYear(), attachments: 0,
      };
      db.documents.unshift(doc);
      db.attachments.forEach((a) => { if (!a.documentNo) a.documentNo = doc.documentNo; });
    }
    Object.assign(doc, { title: payload.title || payload.subject, cost: Number(payload.cost), form: payload });
    return ok({ documentNo: doc.documentNo, status: doc.status }, 600);
  },

  submit: (documentNo, payload) => {
    if (!mock) return http.post(API.nfa.submit(documentNo), payload);
    const doc = db.documents.find((x) => x.documentNo === documentNo);
    if (!doc) return fail(404, 'Error encountered submitting NFA. Please check NFA number and try again');
    if (payload) Object.assign(doc, { title: payload.title || payload.subject, cost: Number(payload.cost), form: payload });
    doc.status = DOC_STATUS.UNDER_APPROVAL; doc.returnStatus = 0;
    return ok({ documentNo, status: doc.status }, 700);
  },

  /** Returned NFA re-submission with reply text (reply_DIVCP -> rtnProcess_Approval). */
  resubmit: (documentNo, replyText, payload, resubmitToId = null) => {
    if (!mock) return http.post(API.nfa.resubmit(documentNo), { replyText, resubmitToId, ...payload });
    const doc = db.documents.find((x) => x.documentNo === documentNo);
    if (doc) { doc.status = DOC_STATUS.UNDER_APPROVAL; doc.returnStatus = 0; }
    return ok({ documentNo, status: DOC_STATUS.UNDER_APPROVAL }, 600);
  },

  remove: (documentNo) => {
    if (!mock) return http.delete(API.nfa.remove(documentNo));
    const doc = db.documents.find((x) => x.documentNo === documentNo);
    if (!doc) return fail(404, 'NFA not found.');
    if (doc.status !== DOC_STATUS.DRAFT) return fail(409, 'Only draft NFAs can be deleted.');
    doc.status = DOC_STATUS.REJECTED; // legacy moves it to the bin
    return ok(true);
  },

  approvals: (documentNo) => (mock ? ok(documentNo ? db.approvalLevels(documentNo) : []) : http.get(API.nfa.approvals(documentNo))),
  clarifications: (documentNo) => (mock ? ok(documentNo ? db.clarifications : []) : http.get(API.nfa.clarifications(documentNo))),

  /** Return Log: [{ id, cycle, action, by, byLevel, to, remark, initialApprover, skipped, date }], oldest first. */
  returnLog: (documentNo) => (mock ? ok(documentNo ? db.returnLog : []) : http.get(API.nfa.returnLog(documentNo))),

  /** Open returns: { returnedBy, question, steps: [{ approverId, name, level, returnedTo, remark, date, isDefault }] }. */
  returnChain: (documentNo) => (mock ? ok(db.returnChain) : http.get(API.nfa.returnChain(documentNo))),

  /** Requirement 4 — advisory AI/heuristic validation of a clarification response before submit. */
  validateClarification: (documentNo, questionText, responseText) => (mock
    ? ok({ status: 'Partially Complete', category: 'Description Information', missing: ['A fuller explanation of the point raised'], suggestion: 'Add: A fuller explanation of the point raised.', explanation: 'Demo mode: heuristic preview only.', llmUsed: false }, 500)
    : http.post(API.nfa.validateClarification(documentNo), { questionText: questionText || '', responseText: responseText || '' })),
  collaborations: (documentNo) => (mock ? ok(documentNo ? db.collaborations : []) : http.get(API.nfa.collaborations(documentNo))),
  activity: (documentNo) => (mock ? ok({ events: [], returns: [] }) : http.get(API.nfa.activity(documentNo))),
  communications: (documentNo) => (mock ? ok([]) : http.get(API.nfa.communications(documentNo))),
  requestAllocation: (body) => (mock ? ok('Request sent.') : http.post(API.nfa.requestAllocation, body)),
  remind: (documentNo, approverId) => (mock ? ok({ sent: true }) : http.post(API.nfa.remind(documentNo), { approverId })),

  /** Release strategy preview for a new NFA (getRouting / gsrou). Empty list = "Release strategy not found". */
  routingPreview: (params) => (mock
    ? ok(db.approvalLevels('').map((r) => ({ ...r, status: 'Waiting', receivedOn: null, actionOn: null })))
    : http.get(API.nfa.routing, params)),

  /** Release strategy ID (NR_CODE), max DoA amount (Lacs) and DoA flag for the creator + type + plan. */
  routingInfo: (params) => (mock ? ok({ routingId: 1001, maxAmount: 1000, isDoa: true }) : http.get(API.nfa.routingInfo, params)),

  customApproverCandidates: (params) => (mock ? ok(db.customApproverCandidates) : http.get(API.nfa.customApprovers, params)),
  saveCustomApprovers: (documentNo, approvers) => (mock ? ok(true, 400) : http.post(API.nfa.saveCustomApprovers(documentNo || 'new'), approvers)),

  report: (documentNo) => (mock ? ok(sampleReport(db.documents.find((x) => x.documentNo === documentNo))) : http.get(API.nfa.report(documentNo))),
};

function sampleForm(doc) {
  return {
    title: doc.title, subject: doc.title, cost: String(doc.cost), docType: doc.docType, budget: 1, linkedProposal: '',
    budgetDetails: '<p>Provision available in FY ' + doc.financialYear + ' capex budget.</p>',
    objective: '<p>Improve plant efficiency and reduce operating cost.</p>', businessChallenge: '', proposal: '<p>' + doc.title + '</p>',
    requiredApproval: '', consequences: '', description: '<p>' + doc.title + '. Detailed justification attached.</p>', priceIncrease: '4.5',
    selectedOUs: [doc.ouCode], totalGain: '', gainType: 0, gainTerm: 0, lossReversible: 0,
  };
}

function sampleReport(doc) {
  if (!doc) return { html: '<p>No data</p>' };
  return {
    documentNo: doc.documentNo, title: doc.title,
    sections: [
      ['NFA Number', doc.documentNo], ['NFA Type', doc.docTypeName], ['Cost (Lacs ₹)', doc.cost], ['Financial Year', doc.financialYear],
      ['Operating Unit', doc.ouName], ['Department', doc.deptName], ['Owner', doc.owner],
    ],
    body: (doc.form?.proposal || doc.form?.description || `<p>${doc.title}</p>`),
  };
}
