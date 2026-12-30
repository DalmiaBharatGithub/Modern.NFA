import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import { STATUS_META, DOC_STATUS } from '../utils/constants';

const mock = appConfig.useMockApi;
const statusText = (x) => {
  if (x.status === DOC_STATUS.UNDER_APPROVAL) return `TO BE ATTENDED BY ${x.pendingWith || 'APPROVER'}`; // getLog_Data rule
  if (x.status === DOC_STATUS.RETURNED) return `RETURNED TO ${x.owner}`;
  return (STATUS_META[x.status]?.label || '').toUpperCase();
};

export const logService = {
  /** Operating Units assigned to the user for a screen (all units for ADMIN / universal approvers). area: FIND | REPORT | DASHBOARD | ACTIVITY */
  myUnits: (area) => (mock ? ok(db.operatingUnits.map((o) => ({ value: o.code, label: o.desc }))) : http.get(API.logs.myUnits, { area })),

  userContext: () => (mock ? ok({ userType: 4, unitApprover: 0, universalApprover: 1, ouId: 11, deptId: 201, defaultFY: '2026-27' }) : http.get(API.logs.userContext)),

  /** POST body mirrors legacy controlProperty (mstrSQL.getLogData) – all values are parameterised server-side. */
  search: (f, area = 'FIND') => {
    if (!mock) return http.post(API.logs.search, { ...f, area });
    const inList = (list, v) => !list?.length || list.map(String).includes(String(v));
    const docNos = (f.documentNos || '').split(',').map((s) => s.trim()).filter(Boolean);
    return ok(db.documents.filter((x) =>
      (!docNos.length || docNos.some((n) => x.documentNo.endsWith(n)))
      && (!f.proposal || x.title.toLowerCase().includes(f.proposal.toLowerCase()))
      && (!f.costFrom || x.cost >= Number(f.costFrom)) && (!f.costTo || x.cost <= Number(f.costTo))
      && (!f.fromDate || x.createdOn.slice(0, 10) >= f.fromDate) && (!f.toDate || x.createdOn.slice(0, 10) <= f.toDate)
      && inList(f.financialYears, x.financialYear) && inList(f.months, new Date(x.createdOn).getMonth() + 1)
      && inList(f.nfaTypes, x.nfaTypeCode) && inList(f.documentTypes, x.docType) && inList(f.statuses, x.status)
      && inList(f.plants, x.ouCode) && inList(f.departments, x.deptCode))
      .map((x) => ({ ...x, statusText: statusText(x) })), 500);
  },

  /** Requirement 6 — Activity Log Report (filtered, chronological per document). */
  activityLog: (filter) => (mock ? ok([], 300) : http.post(API.logs.activityLog, filter)),

  /** Per-stage approval timeline for the given document numbers (Status Summary detail "O-O-O-O" holding days). */
  stages: (documentNos) => {
    const nums = (documentNos || []).map((n) => Number(String(n).replace(/\D/g, ''))).filter((n) => n > 0);
    if (!nums.length) return ok([]);
    if (!mock) return http.post(API.logs.stages, nums);
    return ok([]);
  },
};
