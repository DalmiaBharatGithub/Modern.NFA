// Demo data for Master Maintenance, user groups and release strategy history (mock mode only).
import * as db from './mockDb';
import { MASTER_TABLE_LIST } from '../config/masterTables';

export const lines = [
  { code: 1, ouId: db.operatingUnits[0].code, description: 'Kiln Line 1', active: 1 },
  { code: 2, ouId: db.operatingUnits[0].code, description: 'Kiln Line 2', active: 1 },
  { code: 3, ouId: db.operatingUnits[0].code, description: 'Packing Line (old)', active: 2 },
  { code: 4, ouId: db.operatingUnits[1 % db.operatingUnits.length].code, description: 'Cement Mill 1', active: 1 },
];
export const designationStatus = {}; // code -> 2 when disabled

export const groups = [
  { code: 1, name: 'MDM', description: 'Master Data Management – only members can open Master Maintenance, Release Strategy and User Maintenance', active: 1, system: true },
  { code: 2, name: 'Initiators', description: 'Raise General and Commercial NFAs', active: 1, system: false },
];
export const groupMembers = { 1: db.userMaster.slice(0, 2).map((u) => u.userId), 2: db.userMaster.slice(2, 6).map((u) => u.userId) };
export const groupForms = { 1: ['masters', 'routing', 'mentuser'], 2: ['mfgCapex', 'mfgOpex', 'packingBag', 'fuelproc'] };
export const restrictedForms = { masters: 'MDM', routing: 'MDM', mentuser: 'MDM' };

export const userLines = {};  // userId -> [line codes]
export const userIndividual = {}; // userId -> { form: 1 | 2 }

// Same menus, submenus and buttons as MenuCatalog on the server.
const f = (mainMenu, form, menu, description = '', parent = null, button = false) => ({ mainMenu, form, menu, description, parent, button });
export const forms = [
  f('General NFA', 'mfgCapex', 'CAPEX NFA'), f('General NFA', 'mfgOpex', 'OPEX NFA'),
  f('Commercial NFA', 'packingBag', 'Packing Bag'), f('Commercial NFA', 'fuelproc', 'Fuel & Coal'), f('Commercial NFA', 'commercialService', 'Commercial Service'), f('Commercial NFA', 'CommercialRawMaterial', 'Raw Material'),
  f('Custom NFA', 'customDocument', 'Custom NFA'),
  f('NFA Approval', 'nfaApproval', 'NFA Approval (page)'),
  ...[['approve', 'Approve'], ['reapprove', 'Re-Approve'], ['forward', 'Forward'], ['return', 'Return'], ['reject', 'Reject'], ['review', 'Review'], ['activity', 'Activity'], ['clarification', 'Clarification'],
    ['files', 'Files'], ['collaboration', 'Collaboration'], ['sme', 'SME Review'], ['tsm', 'TSM']].map(([k, l]) => f('NFA Approval', `nfaApproval-${k}`, l, '', null, true)),
  f('Peer Review', 'mpReview', 'Peer Review'), f('SME Review', 'smeReview', 'SME Review'),
  f('Reports', 'reports', 'NFA Register'), f('Reports', 'activityLog', 'Activity Log'), f('Find NFA', 'logs', 'Find NFA'),
  f('Master Maintenance', 'masters', 'All master tables'), ...MASTER_TABLE_LIST.map((t) => f('Master Maintenance', `master-${t.key}`, t.title, '', 'masters')),
  f('Administration', 'mentuser', 'User Maintenance'), f('Employee Sync', 'syncUser', 'Sync Data', '', 'mentuser'), f('Employee Sync', 'missingEmployees', 'Missing Data', '', 'mentuser'), f('Employee Sync', 'discrepancyReport', 'Discrepancy Data', '', 'mentuser'), f('Employee Sync', 'syncErrors', 'Sync Error', '', 'mentuser'), f('Administration', 'authorisation', 'Authorisation', '', 'mentuser'), f('Administration', 'rules', 'Rules'), f('Administration', 'scheduler', 'Scheduler', '', 'mentuser'),
  f('Administration', 'routing', 'Release Strategy'), f('Administration', 'releaseAllocation', 'Release Allocation', '', 'routing'), f('Administration', 'separation', 'Separation'),
];

export const groupsOf = (userId) => groups.filter((g) => (groupMembers[g.code] || []).includes(Number(userId)));

// ---- Rule Management (same decisions as PermissionRules on the server)
const ADMIN_FORMS = ['mentuser', 'routing', 'separation', 'rules'];
const under = (x, list) => list.includes(x.form) || (x.parent && list.includes(x.parent));
const guarded = (x) => under(x, [...ADMIN_FORMS, 'masters']);
const BUTTONS = forms.filter((x) => x.button && x.form !== 'nfaApproval-sme').map((x) => x.form);
const item = (target) => { const x = forms.find((y) => y.form === target); return { component: 'SUBMENU', target, label: x?.menu || target, parent: x?.parent || null, button: !!x?.button, protected: !!x && !!guarded(x) }; };
const SELECTABLE = { 5: ['logs', 'reports'], 6: ['logs', 'reports'], 7: ['logs', 'reports'], 8: ['customDocument'], 9: ['activityLog'] };
const sys = (n, name, description, locked, items) => ({ id: n, code: `RULE_${String(n).padStart(2, '0')}`, name, description, type: 'SYSTEM', locked, active: 1, itemsEditable: ![8, 9].includes(n), users: 0, items, selectable: SELECTABLE[n] || null, assignable: n < 5 || n > 11, userTypes: n === 1 ? [2, 4, 7] : n === 2 ? [2] : [] });
const MDM_FORMS = ['masters', 'mentuser', 'syncUser', 'missingEmployees', 'discrepancyReport', 'syncErrors', 'authorisation', 'routing', 'releaseAllocation', 'separation'];
export const rules = [
  sys(1, 'Default User Permissions', 'Default menus of the user types it is assigned to: NFA Creation, Find NFA, Report and Peer Review.', false, ['mfgCapex', 'mfgOpex', 'logs', 'reports', 'mpReview'].map(item)),
  sys(2, 'NFA Approval Access', 'NFA Approval for the user types it is assigned to, and for every approver of a release strategy or an NFA.', false, ['nfaApproval', ...BUTTONS].map(item)),
  sys(3, 'SME Initiator Access', 'SME Initiator = Yes shows the SME button on the NFA Approval cards.', false, [item('nfaApproval-sme')]),
  sys(4, 'SME Review Access', 'SME = Yes enables SME Review.', false, [item('smeReview')]),
  sys(5, 'User-Specific Access', "Dashboard, Find NFA and Report show only the user's documents of the Operating Units assigned to that user.", true, ['logs', 'reports'].map(item)),
  sys(6, 'Universal Approver and Administrator Access', 'Universal approvers and ADMIN users see all Operating Units in Dashboard, Find NFA and Report.', true, ['logs', 'reports'].map(item)),
  sys(7, 'Operating Unit-Based Access Management', 'Access per Operating Unit is kept in ACCESS_MGMT_TABLE, one entry per user and Operating Unit.', true, ['logs', 'reports'].map(item)),
  sys(8, 'Custom NFA Access', 'Custom NFA has its own permission.', true, [item('customDocument')]),
  sys(9, 'Activity Log Report Access', 'The Activity Log Report follows Rules 5, 6 and 7.', true, [item('activityLog')]),
  sys(10, 'Master Maintenance Access', 'Only ADMIN users can open Master Maintenance.', true, [item('masters')]),
  sys(11, 'Administration Access', 'Only ADMIN users, and MDM users with Administration access in ACCESS_MGMT_TABLE.', true, ADMIN_FORMS.map(item)),
  { ...sys(12, 'Unit MDM User', 'MDM user of one operating unit: Master Maintenance, Administration and HR4U discrepancy report (also by mail), only for the operating unit of the user.', true, MDM_FORMS.map(item)), id: 21, users: 1,
    selectable: forms.map((x) => x.form).filter((x) => !['rules', 'scheduler'].includes(x)) },
  { ...sys(13, 'Universal MDM User', 'MDM user of all operating units: Master Maintenance, Administration and HR4U discrepancy report (also by mail).', true, [...MDM_FORMS, 'rules', 'scheduler'].map(item)), id: 22 },
  { id: 12, code: 'CUSTOM_12', name: 'Commercial team', description: 'Commercial NFAs and Custom NFA', type: 'CUSTOM', locked: false, active: 1, itemsEditable: true, assignable: true, userTypes: [], users: 1, items: [item('packingBag'), item('customDocument')] },
];
export const ruleUsers = { 12: [db.userMaster[3].userId], 21: [db.userMaster[2].userId] };
export const excludedRules = {};   // userId -> [rule ids taken away although the user type has them]
export const userRules = (u) => rules.filter((r) => r.active === 1).map((r) => {
  const base = { id: r.id, code: r.code, name: r.name, description: r.description, type: r.type, canChange: true, note: '' };
  if (!r.assignable) return { ...base, applied: true, source: 'All users', canChange: false, note: 'Applies to everybody' };
  if (r.id === 3 && Number(u.smeInitiator) === 1) return { ...base, applied: true, source: 'SME Initiator = Yes', canChange: false, note: 'Set SME Initiator to No to remove it' };
  if (r.id === 4 && Number(u.smeFlag) === 1) return { ...base, applied: true, source: 'SME = Yes', canChange: false, note: 'Set SME to No to remove it' };
  const typeName = `User type ${db.userTypes.find((t) => t.code === Number(u.userType))?.desc}`;
  const byType = (r.userTypes || []).includes(Number(u.userType)); const out = (excludedRules[u.userId] || []).includes(r.id);
  const source = (ruleUsers[r.id] || []).includes(u.userId) ? 'This user' : byType && !out ? typeName : '';
  return { ...base, applied: !!source, source, note: byType && out ? `Removed for this user; ${typeName} has it` : '' };
});
export const setUserRule = (u, ruleId, applied) => {
  const r = rules.find((x) => x.id === ruleId); const byType = (r.userTypes || []).includes(Number(u.userType));
  ruleUsers[ruleId] = (ruleUsers[ruleId] || []).filter((x) => x !== u.userId); excludedRules[u.userId] = (excludedRules[u.userId] || []).filter((x) => x !== ruleId);
  if (applied && !byType) ruleUsers[ruleId].push(u.userId);
  if (!applied && byType) excludedRules[u.userId].push(ruleId);
  r.users = ruleUsers[ruleId].length;
};
export const catalog = () => ({ menus: [...new Set(forms.map((x) => x.mainMenu))].map((m) => ({ target: m, label: m, submenus: forms.filter((x) => x.mainMenu === m).map((x) => item(x.form)) })) });
export const accessEntries = {};
export const accessOf = (u) => {
  accessEntries[u.userId] ||= [{ ouId: u.ouId, ouName: db.operatingUnits.find((o) => o.code === u.ouId)?.desc, scope: 1, dashboard: 1, findNfa: 1, report: 1, activityLog: 1, adminAccess: 2, active: 1 }];
  return { userId: u.userId, name: u.name, unitName: db.operatingUnits.find((o) => o.code === u.ouId)?.desc, allUnits: Number(u.userType) === 4 || Number(u.superUser) === 1 || Number(u.universalApprover) === 1,
    mdm: groupsOf(u.userId).some((g) => g.name === 'MDM'), entries: accessEntries[u.userId] };
};
export const authorisationRows = (u) => {
  const mine = groupsOf(u.userId); const admin = Number(u.userType) === 4 || Number(u.superUser) === 1; const mdm = mine.some((g) => g.name === 'MDM');
  const granted = accessOf(u).entries.some((e) => e.active === 1 && e.adminAccess === 1);
  const has = new Set(userRules(u).filter((r) => r.applied).map((r) => r.id));
  return forms.map((x) => {
    const individual = Number(userIndividual[u.userId]?.[x.form] || 0);
    const fromGroups = mine.filter((g) => (groupForms[g.code] || []).includes(x.form)).map((g) => g.name);
    const fromRules = rules.filter((r) => (r.type === 'CUSTOM' || [1, 21, 22].includes(r.id)) && r.active === 1 && has.has(r.id) && r.items.some((i) => i.target === x.form)).map((r) => r.name).join(', ') || null;
    const out = (effective, fixed, reason) => ({ ...x, individual, fromGroups, fromRules, restrictedTo: null, effective, fixed, reason });
    if (admin) return out(true, true, 'Administrator');
    if (has.has(21) && !has.has(22) && ['rules', 'scheduler'].includes(x.form)) return out(false, true, 'For all operating units: Admin or Rule 13');
    const mdmRule = rules.find((r) => [21, 22].includes(r.id) && r.active === 1 && has.has(r.id) && under(x, r.items.map((i) => i.target)));
    if (mdmRule) return out(individual !== 2, false, individual === 2 ? 'Individually denied' : `From rule: ${mdmRule.name}`);
    if (under(x, ['masters'])) return out(false, true, 'ADMIN users only (Rule 10)');
    if (x.button) {
      if (individual) return out(individual === 1, false, individual === 1 ? 'Individually granted' : 'Individually denied');
      if (x.form === 'nfaApproval-sme') return Number(u.smeInitiator) === 1 ? out(true, false, 'SME initiator (Rule 3)') : out(false, false, 'Needs SME Initiator = Yes (Rule 3), a rule or a grant');
      return out(true, false, 'NFA Approval (Rule 2)');
    }
    if (under(x, ADMIN_FORMS)) return !(mdm && granted) ? out(false, true, 'ADMIN, or MDM with Administration access (Rule 11)') : out(individual !== 2, false, individual === 2 ? 'Individually denied' : 'MDM with Administration access (Rule 11)');
    if (x.form === 'nfaApproval' && has.has(2)) return out(true, true, 'Approver (Rule 2)');
    if (x.form === 'smeReview' && Number(u.smeFlag) === 1) return out(true, true, 'SME (Rule 4)');
    if (individual === 2) return out(false, false, 'Individually denied');
    if (individual === 1) return out(true, false, 'Individually granted');
    if (fromRules) return out(true, false, `From rule: ${fromRules}`);
    return fromGroups.length ? out(true, false, 'From group') : out(false, false, 'No access');
  });
};

// ---- HR4U synchronisation: error files and master review
export const syncErrorFiles = [{ name: 'HR4U_Sync_Errors_20261223_120000.csv', createdOn: '2026-12-23T12:00:00', issues: 4 }, { name: 'HR4U_Sync_Errors_20261222_120000.csv', createdOn: '2026-12-22T12:00:00', issues: 7 }];
export const reviewed = new Set();
export const masterReview = () => {
  const mm = (field, column, reference, value, blocking, problem, hr4uValue = null, suggested = 0) => ({ field, column, reference, value, blocking, problem, hr4uValue, suggested });
  const row = (u, mismatches) => ({ userId: u.userId, userCode: u.userCode, name: u.name, email: u.email, active: true, ouId: u.ouId, mismatches });
  return { checked: db.userMaster.length, rows: [
    row(db.userMaster[1], [mm('designation', 'NUM_DESIGNATION', 'NFA_DESIGNATION.ND_CODE', '412', true, 'Not found in the master table', 'Senior Manager', 3), mm('lines', 'NUM_LINES', 'NFA_LINE_MASTER.NLM_CODE', '99', true, "Not found in the master table for the user's operating unit")]),
    row(db.userMaster[4], [mm('prg', 'NUM_USER_PRG', 'HR4U', '210', false, "HR4U 'Mechanical Maintenance': not in the department master", 'Mechanical Maintenance')]),
  ].filter((r) => !reviewed.has(r.userId)) };
};

// ---- HR4U reports
const hrRow = (n, name, state, created, modified, extra = {}) => ({ employee: { employeeCode: String(51000 + n), userCode: 51000 + n, name, email: `${name.toLowerCase().replace(' ', '.')}@dalmiabharat.com`, userName: name.toLowerCase().replace(' ', '.'),
  business: 'Cement', operatingUnit: 'Dalmiapuram', department: 'Civil - Plant Maintenance', designation: 'Engineer', businessId: 1, ouId: 12, prgId: 201, designationId: n % 7 === 0 ? 0 : 3, lineId: 0, userType: 7,
  existingUserId: state === 'MISSING' ? null : 1, existingStatus: state === 'MISSING' ? null : state === 'INACTIVE' ? 'Inactive' : 'Active' }, status: 'Active', createdOn: created, modifiedOn: modified, state, blocked: null, ...extra });
const hrRows = Array.from({ length: 180 }, (_, i) => { const d = `2026-12-${String(1 + (i % 24)).padStart(2, '0')}T09:00:00`;
  return hrRow(i + 1, `EMPLOYEE ${String(i + 1).padStart(3, '0')}`, i % 5 === 0 ? 'PRESENT' : i % 17 === 0 ? 'INACTIVE' : 'MISSING', d, d, i % 13 === 0 ? { status: 'Resigned', blocked: 'Status Resigned' } : {}); });
export const missingEmployees = (from, to) => ({ rows: hrRows.map((r, i) => (i === 1 ? { ...r, lastWorkingDate: '2026-11-30T00:00:00', hasLeft: true, blocked: 'The last working date was 30-Nov-2026' } : { lastWorkingDate: null, hasLeft: false, ...r })).filter((r) => r.createdOn.slice(0, 10) >= from && r.createdOn.slice(0, 10) <= to), createdOnKnown: true, modifiedOnKnown: true, truncated: false });
export const importEmployees = (codes) => codes.map((code) => { const r = hrRows.find((x) => x.employee.employeeCode === code);
  if (!r.employee.designationId) return { employeeCode: code, result: 'NeedsInput', message: 'Please complete: Designation', employee: r.employee };
  r.state = 'PRESENT'; return { employeeCode: code, result: 'Created', message: 'User created in NFA', employee: null }; });
export const discrepancies = Array.from({ length: 130 }, (_, i) => ({ runOn: '2026-12-25T12:00:00', employeeCode: String(52000 + i), name: `EMPLOYEE ${i + 1}`, email: `employee${i + 1}@dalmiabharat.com`, ouName: i % 3 ? 'Dalmiapuram' : 'Ariyalur', hr4uUnit: 'Dalmiapuram',
  department: 'Civil - Plant Maintenance', result: i % 9 === 0 ? 'Not saved' : 'Unchanged', field: i % 9 === 0 ? 'Name' : 'Designation', value: i % 9 === 0 ? 'A very long name' : 'Sr. Engineer',
  problem: i % 9 === 0 ? 'The text has 112 characters, NFA allows 100. Shorten it in HR4U' : 'Not found in the designation master; the present value was kept' }));

export const allocations = () => {
  const list = rules.filter((r) => r.active === 1 && r.assignable);
  const rows = db.userMaster.filter((u) => Number(u.active) === 1).flatMap((u) => { const v = db.userMasterView(u);
    const row = (ruleId, byAdmin, detail) => ({ userId: u.userId, userCode: u.userCode, name: u.name, email: u.email, ouName: v.ouName, department: v.deptName, userType: v.userTypeName, ruleId, byAdmin, detail });
    return [...(Number(u.userType) === 4 ? [row(0, false, 'User type Admin')] : []), ...userRules(u).filter((x) => x.applied && list.some((r) => r.id === x.id)).map((x) => row(x.id, x.source === 'This user', x.source === 'This user' ? 'Given to this user by ADMIN on 25-Dec-2026' : x.source))]; });
  return { rows, rules: [{ id: 0, name: 'Administrator', options: 'Every menu, submenu and button, all operating units' }, ...list.map((r) => ({ id: r.id, name: r.type === 'CUSTOM' ? r.name : `Rule ${Number(r.code.slice(-2))} - ${r.name}`, options: r.items.map((i) => i.label).join(', ') }))] };
};

// ---- templates
export const templates = [
  { id: 1, screen: 'FIND_NFA', name: 'Approved this year', content: JSON.stringify({ filters: { statuses: [9] }, cols: [] }), shared: true, canEdit: true, owner: 'ADMIN' },
];
