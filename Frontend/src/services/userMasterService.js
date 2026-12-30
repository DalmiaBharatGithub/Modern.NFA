import { appConfig } from '../config/appConfig';
import { http, httpClient } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import * as adm from '../mocks/mockAdmin';

const mock = appConfig.useMockApi;
const opt = (arr) => arr.map((x) => ({ value: x.code, label: x.desc }));
let nextId = 1100;
const save = (blob, name) => {
  const url = URL.createObjectURL(blob);
  const a = Object.assign(document.createElement('a'), { href: url, download: name });
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

const mockView = (u) => {
  const lineIds = adm.userLines[u.userId] || [];
  const grp = adm.groupsOf(u.userId);
  return { ...db.userMasterView(u), lineIds, lineNames: adm.lines.filter((l) => lineIds.includes(l.code)).map((l) => l.description).join(', '),
    groupIds: grp.map((g) => g.code), groupNames: grp.map((g) => g.name).join(', '),
    designationActive: (adm.designationStatus[u.designation] || 1) === 1 };
};

/** mentuser.aspx – NFA_USER_MASTER maintenance and per-form authorisation (NFA_USER_AUTHORISATION). */
export const userMasterService = {
  list: () => (mock ? ok(db.userMaster.map(mockView)) : http.get(API.users.list)),

  create: (u) => {
    if (!mock) return http.post(API.users.create, u);
    if (db.userMaster.some((x) => Number(x.userCode) === Number(u.userCode))) return fail(409, 'A user with this employee code already exists.');
    if (db.userMaster.some((x) => x.email.toLowerCase() === u.email.trim().toLowerCase())) return fail(409, 'A user with this e-mail address already exists.');
    const row = { ...u, userId: ++nextId, userCode: Number(u.userCode), name: u.name.trim().toUpperCase(), email: u.email.trim(), userName: u.userName.trim(),
      createdOn: new Date().toISOString(), createdBy: 'SANTOSH DASH', changedOn: null, changedBy: '' };
    db.userMaster.push(row);
    adm.userLines[row.userId] = (u.lineIds || []).map(Number);
    (u.groupIds || []).forEach((g) => { adm.groupMembers[g] = [...(adm.groupMembers[g] || []), row.userId]; });
    return ok(mockView(row), 500);
  },

  /** Legacy UPDATE changes only: user type, active, SME initiator, SME flag, unit-universal & universal approver, designation. */
  update: (userId, u) => {
    if (!mock) return http.put(API.users.update(userId), u);
    const row = db.userMaster.find((x) => x.userId === Number(userId));
    if (!row) return fail(404, 'User not found.');
    ['userType', 'active', 'smeInitiator', 'smeFlag', 'unitUniversalApprover', 'universalApprover', 'designation', 'superUser'].forEach((k) => { row[k] = Number(u[k]); });
    row.releaseStrategyId = u.releaseStrategyId ?? null;
    if (u.lineIds) adm.userLines[row.userId] = u.lineIds.map(Number);
    if (u.groupIds) adm.groups.forEach((g) => {
      const m = (adm.groupMembers[g.code] || []).filter((x) => x !== row.userId);
      adm.groupMembers[g.code] = u.groupIds.map(Number).includes(g.code) ? [...m, row.userId] : m;
    });
    Object.assign(row, { changedOn: new Date().toISOString(), changedBy: 'SANTOSH DASH' });
    return ok(mockView(row), 500);
  },

  /**
   * Authorisation screen rows: { form, menu, description, individual (0 inherit / 1 grant / 2 deny), fromGroups[], restrictedTo, effective, reason }.
   * Effective access: active user → group restriction (MDM) → individual denial → individual grant → group grant.
   */
  authorisations: (userId) => {
    if (!mock) return http.get(API.users.authorisations(userId));
    const u = db.userMaster.find((x) => x.userId === Number(userId));
    if (Number(u?.active) !== 1) return fail(422, 'Authorisation is not available for inactive users. Set the user to Active first.');
    return ok(adm.authorisationRows(u));
  },

  /** rows: [{ form, setting }] – 0 = inherit from groups, 1 = grant, 2 = deny. */
  saveAuthorisations: (userId, rows) => {
    if (!mock) return http.put(API.users.authorisations(userId), rows.map((r) => ({ form: r.form, setting: Number(r.individual) || 0 })));
    adm.userIndividual[userId] = Object.fromEntries(rows.filter((r) => Number(r.individual) > 0).map((r) => [r.form, Number(r.individual)]));
    return userMasterService.authorisations(userId);   // re-read, so the caller shows the saved state (same as the API)
  },

  /** Rules of the user: [{ id, code, name, description, type, applied, source, canChange, note }] */
  rules: (userId) => (mock ? ok(adm.userRules(db.userMaster.find((x) => x.userId === Number(userId)))) : http.get(API.users.rules(userId))),
  setRule: (userId, ruleId, applied) => {
    if (!mock) return http.put(API.users.rule(userId, ruleId), { applied });
    adm.setUserRule(db.userMaster.find((x) => x.userId === Number(userId)), ruleId, applied);
    return userMasterService.rules(userId);
  },

  /** User type, Super User and approver flags managed from the Authorisations screen. 1 = yes, 2 = no. */
  approverFlags: (userId) => {
    if (!mock) return http.get(API.users.approverFlags(userId));
    const u = db.userMaster.find((x) => x.userId === Number(userId)) || {};
    return ok({ smeInitiator: Number(u.smeInitiator) || 2, smeFlag: Number(u.smeFlag) || 2, unitUniversalApprover: Number(u.unitUniversalApprover) || 2, universalApprover: Number(u.universalApprover) || 2, userType: Number(u.userType), superUser: Number(u.superUser) || 2 });
  },
  saveApproverFlags: (userId, flags) => {
    if (!mock) return http.put(API.users.approverFlags(userId), flags);
    const u = db.userMaster.find((x) => x.userId === Number(userId));
    if (u) Object.assign(u, flags);
    return userMasterService.approverFlags(userId);
  },

  /** HR4U Excel export: codes = null → all employees. Returns { columns, rows, message }. */
  hr4uExport: (codes) => {
    if (!mock) {
      const call = codes ? httpClient.post(API.users.hr4uExport, { employeeCodes: codes }) : httpClient.get(API.users.hr4uExport);
      return call.then((r) => ({ ...r.data, message: r.message }));
    }
    const src = db.users.map((u, i) => ({ code: String(50000 + i), name: String(u.name).toUpperCase(), email: u.email }));
    const pick = codes ? src.filter((x) => codes.includes(x.code)) : src;
    return ok({ columns: ['emp_code', 'emp_name', 'email'], rows: pick.map((x) => [x.code, x.name, x.email]), fromLocalCopy: false, skipped: 0,
      message: `${pick.length} employee(s) exported.` });
  },

  /** Lines of an OU with status (1 active / 2 inactive). */
  lines: (ouId) => (mock
    ? ok(adm.lines.filter((l) => !ouId || l.ouId === Number(ouId)).map((l) => ({ value: l.code, label: l.description, active: l.active, ouId: l.ouId })))
    : http.get(API.lookups.lines, ouId ? { ouId } : undefined)),

  /** HR4U search → { items, message } (message is set when the API fell back to the last synchronised copy). */
  hr4uSearch: (search) => {
    if (!mock) return httpClient.get(API.users.hr4uSearch, { params: { search } }).then((r) => ({ items: r.data || [], message: r.message || '' }));
    const t = String(search || '').trim().toLowerCase();
    const items = db.users.filter((u) => `${u.name} ${u.email}`.toLowerCase().includes(t)).slice(0, 20).map((u, i) => {
      const hit = db.userMaster.find((x) => x.email.toLowerCase() === String(u.email).toLowerCase());
      return { employeeCode: String(50000 + i), userCode: 50000 + i, name: String(u.name).toUpperCase(), email: u.email, userName: String(u.email).split('@')[0],
        business: '', operatingUnit: '', department: '', designation: '', businessId: 0, ouId: 0, prgId: 0, designationId: 0, userType: 0,
        existingUserId: hit?.userId ?? null, existingStatus: hit ? 'Active' : null, sourceUpdatedOn: null };
    });
    return ok({ items, message: '' });
  },

  /** "Download Search Results" → copies the listed employees from HR4U into the MSSQL employee_master. */
  hr4uDownload: (employeeCodes) => (mock
    ? ok({ pulled: employeeCodes.length, inserted: employeeCodes.length, updated: 0, message: `${employeeCodes.length} employee(s) downloaded.` })
    : httpClient.post(API.users.hr4uDownload, { employeeCodes }).then((r) => ({ ...r.data, message: r.message }))),

  /** Row "Import" → { action: 'Created' | 'Updated' | 'NeedsInput', user, employee, missing, message }. */
  hr4uImport: (employee) => {
    if (!mock) return httpClient.post(API.users.hr4uImport, { employeeCode: employee.employeeCode }).then((r) => ({ ...r.data, message: r.message }));
    const row = employee.existingUserId && db.userMaster.find((x) => x.userId === employee.existingUserId);
    if (row) return ok({ action: 'Updated', user: db.userMasterView(row), employee, missing: [], message: 'User updated in NFA from HR4U.' });
    return ok({ action: 'NeedsInput', user: null, employee, missing: ['Business', 'Operating unit', 'Department', 'Designation', 'User type'], message: 'Please complete the missing values.' });
  },

  /** { allUnits, ouId, ouName }: an MDM user of one unit (Rule 12) maintains only this unit. */
  scope: () => (mock ? ok({ allUnits: true, ouId: null, ouName: null }) : http.get(API.users.scope)),
  /** Report "Missing employees" → { rows: [{ employee, status, createdOn, modifiedOn, state: 'MISSING' | 'INACTIVE' | 'PRESENT', blocked }], createdOnKnown, modifiedOnKnown, truncated } */
  hr4uMissing: ({ from, to, basis }) => (mock ? ok(adm.missingEmployees(from, to, basis)) : http.get(API.users.hr4uMissing, { from, to, basis })),
  /** At most 50 codes → [{ employeeCode, result: 'Created' | 'Updated' | 'NeedsInput' | 'Failed', message, employee }] */
  hr4uImportList: (employeeCodes) => (mock ? ok(adm.importEmployees(employeeCodes), 400) : httpClient.post(API.users.hr4uImportList, { employeeCodes }, { timeout: 5 * 60 * 1000 }).then((r) => r.data)),
  /** Rows of the last synchronisation; notSaved = only employees that could not be saved. */
  hr4uDiscrepancyRows: (notSaved) => (mock ? ok(adm.discrepancies.filter((r) => !notSaved || r.result === 'Not saved')) : http.get(API.users.hr4uDiscrepancyRows, { notSaved })),

  // The first run adds every employee, which takes longer than a normal request.
  hr4uSync: () => (mock
    ? ok({ pulled: 412, inserted: 3, updated: 9, users: { checked: 409, created: 3, updated: 9, notSaved: 1, issues: 4, issueFile: adm.syncErrorFiles[0].name }, message: 'HR4U sync done: 3 new, 9 updated. NFA users: 3 added, 9 updated; 4 problem(s) are in the error file.' })
    : httpClient.post(API.users.hr4uSync, null, { timeout: 30 * 60 * 1000 }).then((r) => ({ ...r.data, message: r.message }))),
  /** Error files of the synchronisation, newest first: [{ name, createdOn, issues }] */
  hr4uSyncErrors: () => (mock ? ok(adm.syncErrorFiles) : http.get(API.users.hr4uSyncErrors)),
  /** Checks one e-mail address from HR4U to NFA → [{ title, state: 'ok' | 'problem' | 'info', detail }] */
  hr4uTrace: (email) => (mock ? ok([
    { title: 'HR4U', state: 'ok', detail: `RANA DEY, employee code 50771, e-mail ${email}, unit 'Rajgangpur', department 'Civil - Plant Maintenance', status 'Serving'.` },
    { title: 'Active employee', state: 'ok', detail: 'Yes.' }, { title: 'Copy (employee_master)', state: 'ok', detail: 'Copied.' },
    { title: 'NFA user', state: 'problem', detail: 'Not in NFA_USER_MASTER. When the checks above are ok, run Sync now or import the employee.' },
  ]) : http.get(API.users.hr4uTrace, { email })),
  /** Excel report of the problems of the last synchronisation. */
  hr4uDiscrepancies: async () => {
    if (mock) return;
    save(await http.download(API.users.hr4uDiscrepancies), `HR4U_Discrepancy_${new Date().toISOString().slice(0, 10)}.xlsx`);
  },
  hr4uSyncErrorFile: async (name) => {
    const blob = mock ? new Blob(['Employee code,Name,E-mail,Result,Field,HR4U value,Problem\r\n50231,DEMO USER,demo@dalmiabharat.com,Created,Line,KILN 9,Not found\r\n'], { type: 'text/csv' }) : await http.download(API.users.hr4uSyncErrorFile(name));
    save(blob, name);
  },

  /** NFA_USER_MASTER values that are not in their master tables → { checked, rows: [{ userId, name, ouId, mismatches: [{ field, column, reference, value, blocking, problem }] }] }. */
  masterReview: () => (mock ? ok(adm.masterReview()) : http.get(API.users.masterReview)),
  /** values: only the corrected fields { businessId?, ouId?, prgId?, designation?, lineIds? }. */
  masterCorrect: (userId, values) => {
    if (!mock) return http.put(API.users.masterCorrect(userId), values);
    adm.reviewed.add(Number(userId)); return ok(true, 300);
  },

  businesses: () => (mock ? ok(opt(db.businesses)) : http.get(API.users.businesses)),
  userTypes: () => (mock ? ok(opt(db.userTypes)) : http.get(API.users.userTypes)),
  /** Designations with status: { value, label, active } – inactive ones are offered only when already assigned. */
  designations: () => (mock
    ? ok(db.designations.map((d) => ({ value: d.code, label: d.desc, active: adm.designationStatus[d.code] || 1 })))
    : http.get(API.users.designations)),
};
