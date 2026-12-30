import { appConfig } from '../config/appConfig';
import { http, httpClient } from './api/httpClient';
import { API } from './api/apiEndpoints';
import { ok } from '../mocks/mockUtils';
import * as demo from '../mocks/mockScheduler';

const saveBlob = (blob, name) => {
  const url = URL.createObjectURL(blob);
  const a = Object.assign(document.createElement('a'), { href: url, download: name });
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

const mock = appConfig.useMockApi;

/** In-app scheduler (NFA_SCHEDULED_JOBS) — Administration. Built-in jobs and own jobs that chain the built-in tasks on a repeat interval. */
export const schedulerService = {
  tasks: () => (mock ? ok(demo.tasks) : http.get(API.scheduler.tasks)),
  jobs: () => (mock ? ok(demo.list()) : http.get(API.scheduler.jobs)),
  create: (body) => (mock ? ok(demo.save(null, body)) : http.post(API.scheduler.jobs, body)),
  update: (id, body) => (mock ? ok(demo.save(id, body)) : http.put(API.scheduler.job(id), body)),
  setActive: (id, active) => (mock ? ok(demo.setActive(id, active)) : http.put(API.scheduler.jobActive(id), null, { params: { active } })),
  remove: (id) => (mock ? ok(demo.remove(id)) : http.delete(API.scheduler.job(id))),
  /** Starts the job in the background and returns its progress: { status, percent, detail, steps: [{ title, status, percent, message, durationMs }] }. */
  runNow: (id) => (mock ? ok(demo.run(id)) : http.post(API.scheduler.jobRun(id))),
  /** Progress of the running or last run; null when the job has not run since the API started. */
  progress: (id) => (mock ? ok(demo.progress(id), 50) : http.get(API.scheduler.jobProgress(id))),
  /** Sources and destinations: [{ id, task, role, kind, title, system, text, note, used, canTest }]. Read only. */
  endpoints: (id) => (mock ? ok(demo.endpoints(id)) : http.get(API.scheduler.jobEndpoints(id))),
  /** Sends one reading request: { ok, request, response, durationMs, columns, rows, total }. The Oracle report can take more than a minute. */
  testEndpoint: (id, endpoint) => (mock ? ok(demo.testEndpoint(id, endpoint), 900) : httpClient.post(API.scheduler.jobEndpointTest(id, endpoint), null, { timeout: 180000 }).then((r) => r.data)),
  /** Error file (CSV) of a run. */
  downloadErrors: async (name) => saveBlob(mock ? demo.errorFile() : await http.download(API.scheduler.errorFile(name)), name),
  logs: (id) => (mock ? ok(demo.logs(id)) : http.get(API.scheduler.jobLogs(id))),
};
