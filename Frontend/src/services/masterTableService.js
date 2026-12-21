import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';

const mock = appConfig.useMockApi;

// In-memory store so the generic master screens are usable in mock/demo mode (no backend).
const store = {};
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
