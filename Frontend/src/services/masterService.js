import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import * as adm from '../mocks/mockAdmin';

const mock = appConfig.useMockApi;
const ouName = (c) => db.operatingUnits.find((o) => o.code === Number(c))?.desc || '';

/** Master Maintenance (MDM only): designations can be enabled / disabled, lines are maintained per OU. Status 1 = Active, 2 = Inactive. */
export const masterService = {
  designations: () => (mock
    ? ok(db.designations.map((d) => ({ code: d.code, description: d.desc, active: adm.designationStatus[d.code] || 1,
      users: db.userMaster.filter((u) => Number(u.designation) === d.code).length })))
    : http.get(API.masters.designations)),

  setDesignationActive: (code, active) => {
    if (!mock) return http.put(API.masters.designationActive(code), { active });
    adm.designationStatus[code] = active; return ok(true);
  },

  lines: (ouId) => (mock
    ? ok(adm.lines.filter((l) => !ouId || l.ouId === Number(ouId)).map((l) => ({ ...l, ouName: ouName(l.ouId),
      users: Object.values(adm.userLines).filter((x) => x.includes(l.code)).length, routings: 0 })))
    : http.get(API.masters.lines, ouId ? { ouId } : undefined)),

  saveLine: (line) => {
    const body = { ouId: Number(line.ouId), description: String(line.description || '').trim(), active: Number(line.active || 1) };
    if (!mock) return line.code ? http.put(API.masters.line(line.code), body) : http.post(API.masters.lines, body);
    if (adm.lines.some((l) => l.ouId === body.ouId && l.description.toLowerCase() === body.description.toLowerCase() && l.code !== line.code)) {
      return fail(409, `Line '${body.description}' already exists for this operating unit.`);
    }
    if (line.code) Object.assign(adm.lines.find((l) => l.code === line.code), body);
    else adm.lines.push({ code: Math.max(0, ...adm.lines.map((l) => l.code)) + 1, ...body });
    return ok(true);
  },
};

/** User groups: members inherit the group's forms; an individual denial on the user still wins. */
export const groupService = {
  list: () => (mock
    ? ok(adm.groups.map((g) => ({ ...g, members: (adm.groupMembers[g.code] || []).length, forms: (adm.groupForms[g.code] || []).length,
      restrictedForms: Object.entries(adm.restrictedForms).filter(([, n]) => n === g.name).map(([f]) => f) })))
    : http.get(API.groups.list)),

  save: (g) => {
    const body = { name: String(g.name || '').trim(), description: g.description || '', active: Number(g.active || 1) };
    if (!mock) return g.code ? http.put(API.groups.item(g.code), body) : http.post(API.groups.list, body);
    if (g.code) Object.assign(adm.groups.find((x) => x.code === g.code), body);
    else adm.groups.push({ code: Math.max(...adm.groups.map((x) => x.code)) + 1, system: false, ...body });
    return ok(true);
  },

  members: (code) => (mock
    ? ok(db.userMaster.filter((u) => (adm.groupMembers[code] || []).includes(u.userId))
      .map((u) => ({ userId: u.userId, userCode: u.userCode, name: u.name, email: u.email, status: Number(u.active) === 1 ? 'Active' : 'Inactive' })))
    : http.get(API.groups.members(code))),

  saveMembers: (code, userIds) => {
    if (!mock) return http.put(API.groups.members(code), { userIds });
    adm.groupMembers[code] = userIds.map(Number); return ok(true);
  },

  forms: (code) => (mock
    ? ok(adm.forms.map((f) => ({ ...f, granted: (adm.groupForms[code] || []).includes(f.form),
      restricted: adm.restrictedForms[f.form] === adm.groups.find((g) => g.code === code)?.name })))
    : http.get(API.groups.forms(code))),

  saveForms: (code, forms) => {
    if (!mock) return http.put(API.groups.forms(code), { forms });
    adm.groupForms[code] = forms; return ok(true);
  },
};
