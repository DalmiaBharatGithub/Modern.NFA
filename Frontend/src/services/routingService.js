import { appConfig } from '../config/appConfig';
import { http, httpClient } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import * as adm from '../mocks/mockAdmin';

const mock = appConfig.useMockApi;
const desc = (arr, c) => arr.find((x) => x.code === Number(c))?.desc || '';
const userName = (id) => db.users.find((u) => u.id === Number(id))?.name.toUpperCase() || String(id);
const userActive = (id) => { const u = db.users.find((x) => x.id === Number(id)); return u ? Number(u.active ?? 1) === 1 : true; };
const sameKey = (r, h) => ['businessId', 'ouId', 'prgId', 'docType', 'budget'].every((k) => Number(r[k]) === Number(h[k]));
const lineName = (c) => adm.lines.find((l) => l.code === Number(c))?.description || '';
const mockLogs = {}; // routingId -> [{ key, when, user, action, rows }]
const snapshot = (r, l) => ({ routingId: r.routingId, level: l.level, approverId: l.approverId, approver: userName(l.approverId), amount: Number(l.amount || 0),
  businessId: r.businessId, business: desc(db.businesses, r.businessId), ouId: r.ouId, ou: desc(db.operatingUnits, r.ouId), prgId: r.prgId,
  prGroup: desc(db.departments, r.prgId), docType: r.docType, docTypeName: desc(db.documentTypes, r.docType), lineId: r.lineId || null,
  line: lineName(r.lineId), budget: r.budget, budgetName: desc(db.budgetMaster, r.budget), active: 1, approverActive: userActive(l.approverId) });
const view = (r) => ({
  routingId: r.routingId, lineId: r.lineId || null, line: lineName(r.lineId),
  levels: r.levels.map((l) => ({
    ...l, approver: userName(l.approverId), approverActive: userActive(l.approverId), business: desc(db.businesses, r.businessId), ou: desc(db.operatingUnits, r.ouId),
    prGroup: desc(db.departments, r.prgId), docTypeName: desc(db.documentTypes, r.docType), budgetName: desc(db.budgetMaster, r.budget),
  })),
});
const findUserByMail = (m) => db.users.find((u) => u.email.toLowerCase() === String(m).trim().toLowerCase());

/** routing.aspx – release strategy maintenance (NFA_ROUTING). */
export const routingService = {
  /** Returns { routingId, levels[] } or null when no active strategy exists for the 5 keys. */
  search: (h) => {
    if (!mock) return http.get(API.routing.search, h).catch((e) => { if (e?.status === 404) return null; throw e; });
    const r = db.routings.find((x) => x.active && sameKey(x, h));
    return ok(r ? view(r) : null);
  },

  /** saveRouting – all levels for one key are saved together; returns the new routing id. */
  create: (h, levels) => {
    if (!mock) return http.post(API.routing.create, { ...h, levels });
    if (db.routings.some((x) => x.active && sameKey(x, h))) return fail(409, 'A release strategy already exists for this combination. Search and delete it first.');
    const routingId = 3100 + db.routings.length + 1;
    db.routings.push({ routingId, ...Object.fromEntries(Object.entries(h).map(([k, v]) => [k, Number(v)])), active: 1,
      levels: levels.map((l, i) => ({ level: i + 1, approverId: Number(l.approverId), amount: Number(l.amount || 0) })) });
    return ok({ routingId }, 600);
  },

  /** deleteRouting – soft delete (NR_ACTIVE = 0). */
  remove: (routingId) => {
    if (!mock) return http.delete(API.routing.remove(routingId));
    const r = db.routings.find((x) => x.routingId === Number(routingId) && x.active);
    if (!r) return fail(404, 'Routing ID not found.');
    r.active = 0;
    return ok({ routingId }, 400);
  },

  /** OU approvers + unit approvers of the OU + universal approvers (Module 4.2). */
  approvers: (params) => (mock
    ? ok(db.users.map((u, i) => ({ value: u.id, label: `${u.name.toUpperCase()} (${u.code}) · ${i % 5 === 0 ? 'Universal approver' : 'OU approver'}` })))
    : http.get(API.routing.approvers, params)),

  /** Change-approver popup: validate an e-mail and return the eligible approver for the OU (404 when not an approver of this OU). */
  resolveApproverByEmail: (ouId, email) => {
    if (!mock) return http.get(API.routing.approverByEmail, { ouId, email });
    const u = findUserByMail(email);
    if (!u) return fail(404, 'No active approver of this operating unit was found for that e-mail address.');
    return ok({ value: u.id, label: `${u.name.toUpperCase()} (${u.code}) · OU approver`, code: String(u.code), name: u.name.toUpperCase(), email: u.email, ouId: Number(ouId), kind: 'OU approver' });
  },

  /** Edit the levels of a saved strategy (same routing ID; previous levels are written to NFA_ROUTING_LOGS). */
  update: (routingId, levels) => {
    const body = { levels: levels.map((l) => ({ level: l.level, approverId: Number(l.approverId), amount: Number(l.amount || 0) })) };
    if (!mock) return httpClient.put(API.routing.update(routingId), body).then((r) => ({ message: r.message }));
    const r = db.routings.find((x) => x.routingId === Number(routingId) && x.active);
    if (!r) return fail(404, 'Release strategy not found or not active.');
    (mockLogs[routingId] ||= []).unshift({ key: String(Date.now()), when: new Date().toISOString(), user: 'SANTOSH DASH', action: 'UPDATE', rows: r.levels.map((l) => ({ ...snapshot(r, l), active: 2 })) });
    r.levels = body.levels;
    return ok({ message: `Release strategy ${routingId} updated.` }, 500);
  },

  /** Copy: creates a new strategy for the target combination; the source is not changed. */
  copy: (sourceRoutingId, h, levels) => {
    const body = { ...h, sourceRoutingId: Number(sourceRoutingId), lineId: h.lineId ? Number(h.lineId) : null,
      levels: levels.map((l) => ({ level: l.level, approverId: Number(l.approverId), amount: Number(l.amount || 0) })) };
    if (!mock) return http.post(API.routing.copy, body);
    if (db.routings.some((x) => x.active && sameKey(x, h))) return fail(409, 'A release strategy already exists for this combination.');
    const routingId = 3100 + db.routings.length + 1;
    db.routings.push({ routingId, ...Object.fromEntries(Object.entries(h).map(([k, v]) => [k, Number(v) || null])), active: 1, levels: body.levels });
    return ok({ routingId }, 600);
  },

  /** Routing Logs popup: { routingId, present[], logs[] (newest first), note }. Read-only. */
  history: (routingId) => {
    if (!mock) return http.get(API.routing.history(routingId));
    const r = db.routings.find((x) => x.routingId === Number(routingId));
    return ok({ routingId: Number(routingId), present: r && r.active ? r.levels.map((l) => snapshot(r, l)) : [], logs: mockLogs[routingId] || [], note: null });
  },

  /**
   * Business + OU search: every active strategy of the OU (PR group, document type, budget, line narrow it when chosen).
   * One row per level: { routingId, level, approverId, approverCode, approver, amount, businessId, business, ouId, ou, prgId, prGroup,
   * docType, docTypeName, lineId, line, budget, budgetName }.
   */
  list: (h) => {
    const q = { businessId: Number(h.businessId), ouId: Number(h.ouId) };
    ['prgId', 'docType', 'budget', 'lineId'].forEach((k) => { if (Number(h[k])) q[k] = Number(h[k]); });
    if (!mock) return http.get(API.routing.list, q);
    const rows = db.routings
      .filter((x) => x.active && x.businessId === q.businessId && x.ouId === q.ouId
        && ['prgId', 'docType', 'budget', 'lineId'].every((k) => !q[k] || Number(x[k] || 0) === q[k]))
      .flatMap((x) => x.levels.map((l) => ({ ...snapshot(x, l), approverCode: String(db.users.find((u) => u.id === Number(l.approverId))?.code || '') })));
    return ok(rows, 400);
  },

  templateData: () => (mock
    ? ok({ businesses: db.businesses.map((b) => ({ code: b.code, name: b.desc })), operatingUnits: db.operatingUnits.map((o) => ({ code: o.code, name: o.desc, businessId: 1 })),
      prGroups: db.departments.map((d) => ({ code: d.code, name: d.desc })), documentTypes: db.documentTypes.map((d) => ({ code: d.code, name: d.desc })),
      lines: adm.lines.filter((l) => l.active === 1).map((l) => ({ code: l.code, name: l.description, ouId: l.ouId, active: 1 })),
      budgets: db.budgetMaster.map((b) => ({ code: b.code, name: b.desc })),
      approvers: db.users.map((u) => ({ id: u.id, code: String(u.code), name: u.name.toUpperCase(), email: u.email, ouId: 12, ouApprover: true, unitApprover: false, universalApprover: false })),
      lineSpecificRouting: false, maxRows: 5000 })
    : http.get(API.routing.templateData)),

  /** Excel upload, step 1: validate every row (nothing saved). */
  uploadValidate: (rows) => {
    if (!mock) return http.post(API.routing.uploadValidate, { rows });
    // mock: rows grouped by Routing ID / combination, no master-data checks
    const groups = new Map();
    rows.forEach((r) => { const k = r.routingId || [r.business, r.operatingUnit, r.prGroup, r.documentType, r.line, r.budget].join('|'); if (!groups.has(k)) groups.set(k, []); groups.get(k).push(r); });
    const strategies = [...groups.values()].map((g) => ({ business: g[0].business, ou: g[0].operatingUnit, prGroup: g[0].prGroup, documentType: g[0].documentType,
      line: g[0].line || '', budget: g[0].budget, rows: g.map((r) => r.rowNumber), valid: true, routingId: Number(g[0].routingId) || null,
      action: Number(g[0].routingId) ? 'Update' : 'New', levels: g.map((r) => ({ level: Number(r.level), approver: r.approver, amount: Number(r.doaLimit || 0) })) }));
    return ok({ totalRows: rows.length, validStrategies: strategies.length, invalidStrategies: 0, errors: [], createdRoutingIds: [], updatedRoutingIds: [], strategies }, 600);
  },

  /** Excel upload, step 2: save all strategies in one transaction (nothing saved when any row has an error). */
  uploadCommit: (rows) => (mock
    ? ok({ totalRows: rows.length, validStrategies: 1, invalidStrategies: 0, errors: [], strategies: [],
      createdRoutingIds: Number(rows[0]?.routingId) ? [] : [3199], updatedRoutingIds: Number(rows[0]?.routingId) ? [Number(rows[0].routingId)] : [] }, 800)
    : http.post(API.routing.uploadCommit, { rows })),
  budgetTypes: () => (mock ? ok(db.budgetMaster.map((b) => ({ value: b.code, label: b.desc }))) : http.get(API.routing.budgetTypes)),

  /**
   * Switch approver, step 1 (search). activity: 1 swap, 2 add after, 3 add before, 4 remove.
   * Returns { approverId, approverName, routings[] (SQL-1), documents[] (SQL-2) } for the anchor approver:
   * the present approver (swap / remove) or the reference approver (add after / before).
   */
  restructurePreview: (r) => {
    const body = { activity: Number(r.activity), presentEmail: r.presentEmail.trim(), otherEmail: (r.otherEmail || '').trim() };
    if (!mock) return http.post(API.routing.restructurePreview, body);
    const ctx = mockActors(body);
    if (ctx.error) return fail(422, ctx.error);
    const { anchor, act } = ctx;
    const routings = [];
    db.routings.filter((x) => x.active).forEach((x) => x.levels.filter((l) => l.approverId === anchor.id).forEach((l) => routings.push({
      routingId: x.routingId, level: l.level, businessId: x.businessId, business: desc(db.businesses, x.businessId), ou: desc(db.operatingUnits, x.ouId),
      prgCode: x.prgId, prGroup: desc(db.departments, x.prgId), docTypeName: desc(db.documentTypes, x.docType),
      budgetFlag: x.budget, budgetName: x.budget === 1 ? 'Budgeted' : 'Unbudgeted', amount: l.amount,
    })));
    const finished = (no) => db.forApproval.filter((f) => f.documentNo === no).every((f) => f.action === 2);
    const documents = db.forApproval.filter((f) => f.approverId === anchor.id && f.level > 0 && (
      act === 4 ? f.action === 1 : act === 1 ? (f.action === null || f.action === 1) : (f.action === null && !finished(f.documentNo))
    )).map((f) => ({ nfaId: f.nfaId, documentNo: f.documentNo, receivedOn: f.receivedOn,
      status: f.action === 1 ? 'DOCUMENT PENDING WITH THE APPROVER' : 'DOCUMENT NOT YET REACHED TO APPROVER' }));
    return ok({ approverId: anchor.id, approverName: anchor.name.toUpperCase(), routings, documents });
  },

  /** Switch approver, step 2 (save) for the rows ticked in the two tables. */
  restructureApply: (r, routings, documents) => {
    const body = { activity: Number(r.activity), presentEmail: r.presentEmail.trim(), otherEmail: (r.otherEmail || '').trim(),
      routings: routings.map((x) => ({ routingId: x.routingId, level: x.level })),
      documents: documents.map((x) => ({ nfaId: x.nfaId, documentNo: x.documentNo })) };
    if (!mock) return http.post(API.routing.restructureApply, body);
    const ctx = mockActors(body);
    if (ctx.error) return fail(422, ctx.error);
    const { anchor, present, other, act } = ctx;
    if (act === 4 && db.forApproval.some((f) => f.approverId === anchor.id && f.action === 1)) {
      return fail(422, 'The approver still has document(s) pending. The approver can be removed only when no document is pending with them.');
    }
    if (!body.routings.length && (act === 4 || !body.documents.length)) return fail(400, 'Please select at least one row and try again.');
    const shift = (list, level) => list.forEach((x) => { if (x.level >= level) x.level += 1; });

    // Documents first so a failed check leaves routing untouched
    body.documents.forEach((d) => {
      const rows = db.forApproval.filter((f) => f.documentNo === d.documentNo);
      const row = rows.find((f) => f.approverId === anchor.id);
      if (!row) return;
      if (act === 1) { row.approverId = other.id; return; }
      const at = act === 2 ? row.level + 1 : row.level;
      shift(rows, at);
      db.forApproval.push({ nfaId: row.nfaId, documentNo: row.documentNo, approverId: present.id, level: at, action: null, receivedOn: null });
    });

    body.routings.forEach((sel) => {
      const rt = db.routings.find((x) => x.routingId === sel.routingId && x.active);
      const idx = rt?.levels.findIndex((l) => l.level === sel.level && l.approverId === anchor.id) ?? -1;
      if (idx < 0) return;
      if (act === 1) rt.levels[idx].approverId = other.id;
      else if (act === 4) rt.levels.splice(idx, 1);
      else {
        const at = act === 2 ? sel.level + 1 : sel.level;
        shift(rt.levels, at);
        rt.levels.push({ level: at, approverId: present.id, amount: rt.levels[idx].amount });
      }
      rt.levels.sort((a, b) => a.level - b.level).forEach((l, i) => { l.level = i + 1; }); // MAINTAIN_RS_LEVEL
    });
    return ok('All routing successfully restructured', 600);
  },
};

/** Mock counterpart of ResolveActorsAsync: who is the anchor (drives both tables) for each activity. */
function mockActors({ activity: act, presentEmail, otherEmail }) {
  if (!(act >= 1 && act <= 4)) return { error: 'Please select a action and try again' };
  const present = findUserByMail(presentEmail);
  if (!present) return { error: 'Please check present user e-mail address and try again' };
  if (act === 4) return { act, present, anchor: present };
  const other = findUserByMail(otherEmail);
  if (!other) return { error: 'Please check new user e-mail address and try again' };
  if (other.id === present.id) return { error: 'Both e-mail addresses are the same, please check and try again' };
  return { act, present, other, anchor: act === 1 ? present : other };
}
