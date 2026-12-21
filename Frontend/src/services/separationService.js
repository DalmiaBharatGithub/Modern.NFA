import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';

const mock = String(import.meta.env.VITE_USE_MOCK) === 'true';

/** Approvers about to separate (employee_master.last_working_date) who still have documents pending with them. */
export const separationService = {
  list: () => {
    if (!mock) return http.get(API.separation.list);
    return Promise.resolve([
      { userId: 101, userCode: 50231, name: 'Ramesh Kumar', mail: 'ramesh.kumar@dalmiabharat.com', lastWorkingDate: '18-12-2026', daysLeft: 6, separated: false, pendingCount: 3, pendingDocs: ['NFA/2026/000912', 'NFA/2026/000918', 'NFA/2026/000931'] },
      { userId: 102, userCode: 50488, name: 'Anita Shah', mail: 'anita.shah@dalmiabharat.com', lastWorkingDate: '05-12-2026', daysLeft: -7, separated: true, pendingCount: 1, pendingDocs: ['NFA/2026/000877'] },
    ]);
  },
  notify: () => {
    if (!mock) return http.post(API.separation.notify, {});
    return Promise.resolve({ queued: 1 });
  },
};
