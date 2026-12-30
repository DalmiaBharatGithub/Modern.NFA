import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as db from '../mocks/mockDb';
import * as adm from '../mocks/mockAdmin';

const mock = appConfig.useMockApi;

/** Rule Management: built-in rules 1-13, custom rules and the Operating Unit access of a user (ACCESS_MGMT_TABLE). */
export const ruleService = {
  list: () => (mock ? ok(adm.rules) : http.get(API.rules.list)),
  /** { rules: [{ id, name, options }], rows: [{ userId, userCode, name, email, ouName, department, userType, ruleId, byAdmin, detail }] } */
  allocations: () => (mock ? ok(adm.allocations()) : http.get(API.rules.allocations)),
  catalog: () => (mock ? ok(adm.catalog()) : http.get(API.rules.catalog)),

  /** rule: { id?, name, description, active, items: [{ component, target }], userTypes: [code] } */
  save: (rule) => {
    const body = { name: rule.name, description: rule.description, active: Number(rule.active), items: rule.items.map((i) => ({ component: 'SUBMENU', target: i.target })),
      userTypes: (rule.userTypes || []).map(Number) };
    if (!mock) return rule.id ? http.put(API.rules.item(rule.id), body) : http.post(API.rules.list, body);
    if (adm.rules.some((r) => r.name.toLowerCase() === rule.name.trim().toLowerCase() && r.id !== rule.id)) return fail(409, `A rule named '${rule.name}' already exists.`);
    const row = adm.rules.find((r) => r.id === rule.id);
    if (row) Object.assign(row, { ...body, items: rule.items });
    else { const id = Math.max(...adm.rules.map((r) => r.id)) + 1; adm.rules.push({ id, code: `CUSTOM_${id}`, type: 'CUSTOM', locked: false, itemsEditable: true, assignable: true, users: 0, ...body, items: rule.items }); }
    return ok(row || adm.rules[adm.rules.length - 1], 300);
  },
  remove: (id) => {
    if (!mock) return http.delete(API.rules.item(id));
    adm.rules.splice(adm.rules.findIndex((r) => r.id === id), 1); return ok(true);
  },
  users: (id) => (mock ? ok(db.userMaster.filter((u) => (adm.ruleUsers[id] || []).includes(u.userId))) : http.get(API.rules.users(id))),
  /** Returns the names of users whose individual "Deny" still overrides the rule. */
  saveUsers: (id, userIds) => {
    if (!mock) return http.put(API.rules.users(id), { userIds });
    adm.ruleUsers[id] = userIds.map(Number); adm.rules.find((r) => r.id === id).users = userIds.length; return ok([]);
  },

  access: (userId) => (mock ? ok(adm.accessOf(db.userMaster.find((u) => u.userId === Number(userId)))) : http.get(API.rules.access(userId))),
  saveAccess: (userId, entries) => {
    if (!mock) return http.put(API.rules.access(userId), entries);
    adm.accessEntries[userId] = entries; return ruleService.access(userId);
  },
};
