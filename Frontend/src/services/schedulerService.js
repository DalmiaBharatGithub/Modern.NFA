import { appConfig } from '../config/appConfig';
import { http } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';

const mock = appConfig.useMockApi;

/** In-app scheduler (NFA_SCHEDULED_JOBS) — Administration. Jobs chain built-in tasks on a repeat interval. */
export const schedulerService = {
  tasks: () => (mock ? ok([]) : http.get(API.scheduler.tasks)),
  jobs: () => (mock ? ok([]) : http.get(API.scheduler.jobs)),
  create: (body) => (mock ? ok(body) : http.post(API.scheduler.jobs, body)),
  update: (id, body) => (mock ? ok(body) : http.put(API.scheduler.job(id), body)),
  setActive: (id, active) => (mock ? ok('ok') : http.patch(API.scheduler.jobActive(id), null, { params: { active } })),
  remove: (id) => (mock ? ok('ok') : http.delete(API.scheduler.job(id))),
  runNow: (id) => (mock ? ok('Executed.') : http.post(API.scheduler.jobRun(id))),
  logs: (id) => (mock ? ok([]) : http.get(API.scheduler.jobLogs(id))),
};
