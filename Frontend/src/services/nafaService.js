import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';

const mock = appConfig.useMockApi;

/** NAFA – NFA chat assistant. The API does the understanding and the search; this is a thin client. */
export const nafaService = {
  /** Send one chat message. `context` = filter of the previous reply (lets the user narrow results). */
  chat: (message, context) => (mock ? ok(mockChat(message, context), 600) : http.post(API.agent.chat, { message, context })),

  /** Re-run the current search: remove a filter chip, or switch to count / list / export. */
  query: (filter, intent, removeChip) => (mock ? ok(mockQuery(filter, intent, removeChip), 400) : http.post(API.agent.query, { filter, intent, removeChip })),

  /** Download an Excel file produced by NAFA (blob download – the bearer token is attached by Axios). */
  async download(exp) {
    const blob = mock
      ? new Blob([mockCsv()], { type: 'text/csv' })
      : await http.download(API.agent.download(exp.id));
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url; a.download = mock ? exp.fileName.replace(/\.xlsx$/, '.csv') : exp.fileName;
    document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 2000);
  },
};

// ---------------------------------------------------------------------------
// Mock mode (VITE_USE_MOCK_API=true): a small imitation so the UI can be demonstrated without the API.
// ---------------------------------------------------------------------------
const statusText = { 0: 'Draft', 1: 'Under approval', 2: 'Under approval', 5: 'Rejected', 7: 'Returned', 9: 'Approved' };
const rowOf = (d) => ({
  documentNo: d.documentNo, docNumber: Number(d.documentNo.split('/').pop()), title: d.title, financialYear: d.financialYear,
  createdOn: d.createdOn, createdBy: d.owner, plant: d.ouName, department: d.deptName, nfaType: d.nfaTypeName, docType: d.docTypeName,
  cost: d.cost, status: d.status === 2 ? 1 : d.status, statusText: statusText[d.status], pendingWith: d.pendingWith || '',
});
const empty = () => ({ docNumbers: [], fyStartYears: [], plantIds: [], plantNames: [], fromDate: null, toDate: null, createdBy: null, createdByIds: [], approvedBy: null, approvedByIds: [], pendingWith: null, pendingWithIds: [], statuses: [], keyword: null });

function apply(f) {
  return db.documents.filter((d) => {
    const r = rowOf(d);
    if (f.docNumbers.length && !f.docNumbers.includes(r.docNumber)) return false;
    if (f.statuses.length && !f.statuses.includes(r.status)) return false;
    if (f.plantNames.length && !f.plantNames.some((p) => (r.plant || '').toLowerCase().includes(p.toLowerCase()))) return false;
    if (f.keyword && !r.title.toLowerCase().includes(f.keyword.toLowerCase())) return false;
    return true;
  }).map(rowOf);
}

function chips(f) {
  const c = [];
  if (f.docNumbers.length) c.push({ key: 'doc', label: `NFA no. ${f.docNumbers.join(', ')}` });
  f.plantNames.forEach((p, i) => c.push({ key: `plant:${f.plantIds[i]}`, label: `Plant: ${p}` }));
  f.statuses.forEach((s) => c.push({ key: `status:${s}`, label: statusText[s] }));
  if (f.keyword) c.push({ key: 'keyword', label: `About "${f.keyword}"` });
  return c;
}

function run(f, intent) {
  const rows = apply(f);
  const reply = { intent, engine: 'demo', filter: f, chips: chips(f), total: rows.length, rows: [], documents: [], byStatus: [], byPlant: [], suggestions: [] };
  if (intent === 'detail') {
    reply.documents = rows.map((r) => ({ summary: r, business: 'Cement', budget: 'Budgeted', approvedOn: r.status === 9 ? r.createdOn : null, attachments: 2, levels: db.approvalLevels(r.documentNo) }));
    reply.text = rows.length ? `Here are the details of NFA ${rows[0].documentNo}.` : `I couldn't find NFA no. ${f.docNumbers.join(', ')}.`;
    reply.suggestions = ['Download this in Excel'];
  } else if (intent === 'count') {
    const by = {}; rows.forEach((r) => { by[r.statusText] = (by[r.statusText] || 0) + 1; });
    reply.byStatus = Object.entries(by).map(([label, count]) => ({ label, count }));
    const bp = {}; rows.forEach((r) => { bp[r.plant] = (bp[r.plant] || 0) + 1; });
    reply.byPlant = Object.entries(bp).map(([label, count]) => ({ label, count }));
    reply.text = `There are ${rows.length} NFAs (demo data).`;
    reply.suggestions = ['Show the list', 'Only approved', 'Download in Excel'];
  } else if (intent === 'export') {
    reply.export = { id: 'demo', fileName: 'NAFA_NFA_Search_demo.xlsx', rows: rows.length, expiresAt: new Date(Date.now() + 3600e3).toISOString(), url: '#' };
    reply.text = `Your file is ready with ${rows.length} NFAs (demo data downloads as CSV).`;
  } else {
    reply.intent = 'list'; reply.rows = rows;
    reply.text = rows.length ? `I found ${rows.length} NFAs (demo data).` : 'I found no NFAs.';
    reply.suggestions = ['Download in Excel', 'Only approved', 'How many by status?'];
  }
  return reply;
}

function mockChat(message, context) {
  const m = message.toLowerCase().trim();
  if (/^(hi|hello|hey|help)\b/.test(m)) return { intent: 'help', engine: 'demo', filter: context || empty(), chips: [], text: "Hi! I'm NAFA (demo mode). Try \"NFA 121\", \"how many NFAs\", \"only approved\" or \"download in Excel\".", suggestions: ['NFA 121', 'How many NFAs?', 'List pending NFAs'] };
  if (/\b(reset|clear)\b/.test(m)) return { intent: 'reset', engine: 'demo', filter: empty(), chips: [], text: 'Cleared. What would you like to find?', suggestions: ['How many NFAs?'] };
  const narrow = /^(only|just|now|and)\b|\b(these|them)\b/.test(m) || /excel|download|export/.test(m);
  const f = narrow && context ? { ...context } : empty();
  const num = m.match(/(?:nfa|no\.?|#)\s*(\d{1,7})\b|^\s*(\d{1,7})\s*$/);
  if (num) f.docNumbers = [Number(num[1] || num[2])];
  if (/\bapproved\b/.test(m)) f.statuses = [9];
  if (/\b(pending|under approval)\b/.test(m)) f.statuses = [1];
  if (/\brejected\b/.test(m)) f.statuses = [5];
  db.operatingUnits.forEach((o) => { if (m.includes(o.desc.toLowerCase().split(' ')[0])) { f.plantIds = [o.code]; f.plantNames = [o.desc]; } });
  const intent = /excel|download|export/.test(m) ? 'export' : /how many|count|total/.test(m) ? 'count' : num ? 'detail' : 'list';
  return run(f, intent);
}

function mockQuery(filter, intent, removeChip) {
  const f = { ...filter, plantIds: [...filter.plantIds], plantNames: [...filter.plantNames], statuses: [...filter.statuses], docNumbers: [...filter.docNumbers] };
  if (removeChip) {
    const [k, v] = removeChip.split(':');
    if (k === 'doc') f.docNumbers = [];
    if (k === 'status') f.statuses = f.statuses.filter((s) => String(s) !== v);
    if (k === 'plant') { const i = f.plantIds.map(String).indexOf(v); if (i >= 0) { f.plantIds.splice(i, 1); f.plantNames.splice(i, 1); } }
    if (k === 'keyword') f.keyword = null;
  }
  return run(f, intent);
}

function mockCsv() {
  const head = 'NFA Number,Title,FY,Plant,Status,Cost (Lacs)\n';
  return head + db.documents.map((d) => [d.documentNo, `"${d.title}"`, d.financialYear, d.ouName, statusText[d.status], d.cost].join(',')).join('\n');
}
