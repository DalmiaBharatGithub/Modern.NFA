import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';

const mock = appConfig.useMockApi;

// In-memory store so the generic master screens are usable in mock/demo mode (no backend).
const store = {
  'function-group': [{ CFG_CODE: 201, CFG_DESC: 'CPM' }, { CFG_CODE: 202, CFG_DESC: 'IT' }, { CFG_CODE: 203, CFG_DESC: 'MM' }],
  functions: [{ NF_CODE: 1, NF_GROUP: 201, NF_DESC: 'CPM', NF_FUNCTION_HRNM: 'Civil - Plant Maintenance', NF_ACTIVE: 1 }, { NF_CODE: 2, NF_GROUP: 202, NF_DESC: 'IT', NF_FUNCTION_HRNM: 'Information Technology', NF_ACTIVE: 1 },
    { NF_CODE: 3, NF_GROUP: 203, NF_DESC: 'MM', NF_FUNCTION_HRNM: 'Mechanical Maintenance', NF_ACTIVE: 0 }],
};
Object.values(store).flat().forEach((r) => { r.__id = r.CFG_CODE ?? r.NF_CODE; });
const seed = (key) => (store[key] ??= []);

/** Generic master-table maintenance. Rows are plain objects keyed by DB column name. 1 = Active, 2 = Inactive. */
export const masterTableService = {
  list: (key) => (mock ? ok([...seed(key)]) : http.get(API.masters.table(key))),

  create: (key, values) => {
    if (!mock) return http.post(API.masters.table(key), { values });
    const rows = seed(key);
    const id = Math.max(0, ...rows.map((r) => Number(r.__id) || 0)) + 1;
    rows.push({ __id: id, ...values });
    return ok({ id });
  },

  update: (key, id, values) => {
    if (!mock) return http.put(API.masters.tableRow(key, id), { values });
    const row = seed(key).find((r) => String(r.__id) === String(id));
    if (row) Object.assign(row, values);
    return ok(true);
  },

  setActive: (key, id, active, activeCol) => {
    if (!mock) return http.put(API.masters.tableActive(key, id), { active });
    const row = seed(key).find((r) => String(r.__id) === String(id));
    if (row && activeCol) row[activeCol] = active;
    return ok(true);
  },
};
