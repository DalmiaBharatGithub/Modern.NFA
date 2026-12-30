import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok, fail } from '../mocks/mockUtils';
import * as adm from '../mocks/mockAdmin';

const mock = appConfig.useMockApi;
const OLD_KEY = 'nfa.findNfa.templates';   // earlier versions kept the templates in the browser

/** Saved Find NFA templates (NFA_TEMPLATE): { id, name, content (JSON), shared, canEdit, owner }. */
export const templateService = {
  list: () => (mock ? ok(adm.templates) : http.get(API.templates.list, { screen: 'FIND_NFA' })),

  save: ({ name, content, shared }) => {
    if (!mock) return http.post(API.templates.list, { screen: 'FIND_NFA', name, content: JSON.stringify(content), shared });
    const row = adm.templates.find((t) => t.name === name && t.shared === shared);
    if (row) row.content = JSON.stringify(content);
    else adm.templates.push({ id: Date.now(), screen: 'FIND_NFA', name, content: JSON.stringify(content), shared, canEdit: true, owner: 'SANTOSH DASH' });
    return ok(row || adm.templates[adm.templates.length - 1], 300);
  },
  remove: (id) => {
    if (!mock) return http.delete(API.templates.item(id));
    const i = adm.templates.findIndex((t) => t.id === id);
    if (i < 0) return fail(404, 'Template not found.');
    adm.templates.splice(i, 1); return ok(true);
  },

  /** Moves templates saved in this browser to the server once, as personal templates. A template that cannot be saved stays in the browser. */
  async importFromBrowser(existingNames) {
    let old = [];
    try { old = JSON.parse(localStorage.getItem(OLD_KEY) || '[]'); } catch { /* unreadable: nothing to move */ }
    if (!Array.isArray(old) || !old.length) return 0;
    const left = [];
    for (const t of old) {
      if (existingNames.has(t.name)) { left.push(t); continue; }
      try { await templateService.save({ name: t.name, content: { filters: t.filters, cols: t.cols }, shared: false }); } catch { left.push(t); }
    }
    try { if (left.length) localStorage.setItem(OLD_KEY, JSON.stringify(left)); else localStorage.removeItem(OLD_KEY); } catch { /* ignore */ }
    return old.length - left.length;
  },
};
