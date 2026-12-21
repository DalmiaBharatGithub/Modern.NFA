import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import { BUDGET_PLAN, STATUS_META } from '../utils/constants';

const mock = appConfig.useMockApi;
const opt = (arr) => arr.map((x) => ({ value: x.code, label: x.desc }));

export const lookupService = {
  documentTypes: (params = {}) => mock
    ? ok(opt(db.documentTypes.filter((t) => (params.screen && params.screen !== 'F1311461518131' ? t.screen === params.screen : !t.screen && (!params.nfaType || t.group === params.nfaType)))).map((o) => ({ ...o, isCustom: db.documentTypes.find((t) => t.code === o.value)?.isCustom })))
    : http.get(API.lookups.documentTypes, params),
  budgetPlans: () => (mock ? ok(BUDGET_PLAN) : http.get(API.lookups.budgetPlans)),
  operatingUnits: (params = {}) => (mock ? ok(opt(db.operatingUnits)) : http.get(API.lookups.operatingUnits, params)),
  operatingUnitsByRule: (params) => (mock ? ok(opt(db.operatingUnits.slice(1))) : http.get(API.lookups.operatingUnitsByRule, params)),
  departments: () => (mock ? ok(opt(db.departments)) : http.get(API.lookups.departments)),
  financialYears: () => (mock ? ok(db.financialYears.map((y) => ({ value: y, label: y }))) : http.get(API.lookups.financialYears)),
  nfaTypes: () => (mock ? ok(opt(db.nfaTypes)) : http.get(API.lookups.nfaTypes)),
  allDocumentTypes: () => (mock ? ok(opt(db.documentTypes)) : http.get(API.lookups.documentTypes)),
  statuses: () => (mock ? ok(Object.entries(STATUS_META).map(([v, m]) => ({ value: Number(v), label: m.label }))) : http.get(API.lookups.statuses)),
  // Approved NFAs (current + previous FY, same OU) for the Linked Proposal picker.
  approvedProposals: (ou) => (mock
    ? ok((db.documents || []).filter((d) => Number(d.status) === 9 || d.statusText === 'Approved').slice(0, 20).map((d) => ({ documentNo: d.documentNo, proposalText: d.title, year: d.financialYear || '' })))
    : http.get(API.lookups.approvedProposals, { ou })),
  users: (search = '') => (mock
    ? ok(db.users.filter((u) => u.name.toLowerCase().includes(search.toLowerCase())).map((u) => ({ value: u.id, label: `${u.name} (${u.code})` })))
    : http.get(API.lookups.users, { search })),
};
