import { appConfig } from '../config/appConfig';
import { http, httpClient } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import * as adm from '../mocks/mockAdmin';

const mock = appConfig.useMockApi;
const opt = (arr) => arr.map((x) => ({ value: x.code, label: x.desc }));
let nextId = 1100;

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
    ['userType', 'active', 'smeInitiator', 'smeFlag', 'unitUniversalApprover', 'universalApprover', 'designation'].forEach((k) => { row[k] = Number(u[k]); });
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
    const mine = adm.groupsOf(userId);
    const admin = Number(u.userType) === 4;
    return ok(adm.forms.map((f) => {
      const individual = Number(adm.userIndividual[userId]?.[f.form] || 0);
      const fromGroups = mine.filter((g) => (adm.groupForms[g.code] || []).includes(f.form)).map((g) => g.name);
      const restrictedTo = adm.restrictedForms[f.form] || null;
      const blocked = restrictedTo && !mine.some((g) => g.name === restrictedTo);
      const effective = !blocked && (admin || (individual !== 2 && (individual === 1 || fromGroups.length > 0)));
      const reason = blocked ? 'Group restricted (not a member)' : admin ? 'Administrator' : individual === 2 ? 'Individually denied' : individual === 1 ? 'Individually granted' : fromGroups.length ? 'From group' : 'No access';
      return { ...f, individual, fromGroups, restrictedTo, effective, reason };
    }));
  },

  /** rows: [{ form, setting }] – 0 = inherit from groups, 1 = grant, 2 = deny. */
  saveAuthorisations: (userId, rows) => {
    if (!mock) return http.put(API.users.authorisations(userId), rows.map((r) => ({ form: r.form, setting: Number(r.individual) || 0 })));
    adm.userIndividual[userId] = Object.fromEntries(rows.filter((r) => Number(r.individual) > 0).map((r) => [r.form, Number(r.individual)]));
    return userMasterService.authorisations(userId);   // re-read, so the caller shows the saved state (same as the API)
  },

  /** Approver flags (SME & universal approver) managed from the Authorisations screen. 1 = yes, 2 = no. */
  approverFlags: (userId) => {
    if (!mock) return http.get(API.users.approverFlags(userId));
    const u = db.userMaster.find((x) => x.userId === Number(userId)) || {};
    return ok({ smeInitiator: Number(u.smeInitiator) || 2, smeFlag: Number(u.smeFlag) || 2, unitUniversalApprover: Number(u.unitUniversalApprover) || 2, universalApprover: Number(u.universalApprover) || 2 });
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

  hr4uSync: () => (mock ? ok({ pulled: 0, inserted: 0, updated: 0 }) : httpClient.post(API.users.hr4uSync).then((r) => ({ ...r.data, message: r.message }))),

  businesses: () => (mock ? ok(opt(db.businesses)) : http.get(API.users.businesses)),
  userTypes: () => (mock ? ok(opt(db.userTypes)) : http.get(API.users.userTypes)),
  /** Designations with status: { value, label, active } – inactive ones are offered only when already assigned. */
  designations: () => (mock
    ? ok(db.designations.map((d) => ({ value: d.code, label: d.desc, active: adm.designationStatus[d.code] || 1 })))
    : http.get(API.users.designations)),
};
