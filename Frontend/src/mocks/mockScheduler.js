// Demo data of the Scheduler (mock mode only). A run takes a few seconds, so that the progress bar and the steps can be seen.
const STEP_MS = 1500;
const STEPS = {
  EMPLOYEE_SYNC: ['Read employees from HR4U', 'Save employee_master', 'Update NFA users', 'Write error file'],
  MAIL_DISPATCH: ['Read waiting mails', 'Send mails'],
  SEPARATION_ALERTS: ['Find separating approvers', 'Queue alert mails'],
  STUCK_NFA_ALERTS: ['Find NFAs with an inactive approver', 'Queue alert mails'],
  CLEAN_UP: ['Remove expired sign-in sessions', 'Remove old run history'],
};
export const tasks = [
  { key: 'EMPLOYEE_SYNC', title: 'HR4U Employee Sync', description: 'Copies new and changed employees from HR4U and updates the NFA users.' },
  { key: 'MAIL_DISPATCH', title: 'Mail Dispatch', description: 'Sends the waiting mails of NFA_COMMUNICATION by SMTP. Enable it only when no other job (old application, SQL Agent) sends them, otherwise mails go out twice.' },
  { key: 'SEPARATION_ALERTS', title: 'Separation Alerts', description: 'Informs about approvers who leave within 7 days while NFAs are pending with them.' },
  { key: 'STUCK_NFA_ALERTS', title: 'Stuck-NFA Alerts', description: 'Informs MDM about NFAs that are pending with an inactive approver.' },
  { key: 'CLEAN_UP', title: 'Clean-up', description: 'Removes sign-in sessions that expired more than 30 days ago and run history older than 90 days. NFA data and logs are not touched.' },
];
const stamp = (t) => new Date(t - new Date().getTimezoneOffset() * 60000).toISOString().replace('T', ' ').slice(0, 19);
const jobs = tasks.map((t, i) => ({ id: i + 1, name: t.title, description: t.description, steps: [t.key], intervalMinutes: [60, 1, 1440, 1440, 1440][i], active: [1, 0, 1, 1, 0][i] === 1,
  lastRun: null, nextRun: null, lastStatus: null, builtIn: true }));
const runs = {}; const history = {};

export const progress = (id) => {
  const r = runs[id]; if (!r) return null;
  const at = Date.now() - r.start; const n = Math.floor(at / STEP_MS); const done = n >= r.titles.length;
  const steps = r.titles.map((title, i) => ({ title, status: i < n ? 'DONE' : i === n ? 'RUNNING' : 'WAITING', percent: i < n ? 100 : i === n ? Math.round(((at % STEP_MS) / STEP_MS) * 100) : 0,
    message: i < n ? 'Completed' : '', startedOn: i <= n ? stamp(r.start + i * STEP_MS) : null, durationMs: i < n ? STEP_MS : i === n ? at % STEP_MS : 0 }));
  if (done && !r.logged) {
    r.logged = true; const j = jobs.find((x) => x.id === id);
    Object.assign(j, { lastRun: stamp(r.start), lastStatus: 'Success' });
    (history[id] ||= []).unshift({ id: Date.now(), jobId: id, runAt: stamp(r.start), status: 'Success', detail: id === 1 ? 'Demo run completed. 4 problem(s).' : 'Demo run completed.', durationMs: r.titles.length * STEP_MS, errorFiles: id === 1 ? ['HR4U_Sync_Errors_20261224_090000.csv'] : [] });
  }
  return { jobId: id, name: jobs.find((x) => x.id === id)?.name, status: done ? 'DONE' : 'RUNNING', percent: Math.min(100, Math.round((at / (STEP_MS * r.titles.length)) * 100)), startedBy: 'SANTOSH DASH',
    startedOn: stamp(r.start), finishedOn: done ? stamp(r.start + STEP_MS * r.titles.length) : null, durationMs: Math.min(at, STEP_MS * r.titles.length), detail: done ? 'Demo run completed.' : '', steps };
};
export const list = () => jobs.map((j) => ({ ...j, running: progress(j.id)?.status === 'RUNNING', errorFiles: history[j.id]?.[0]?.errorFiles || [] }));
export const run = (id) => { runs[id] = { start: Date.now(), titles: jobs.find((j) => j.id === id).steps.flatMap((k) => STEPS[k]) }; return progress(id); };
export const logs = (id) => history[id] || [];
export const setActive = (id, active) => { jobs.find((j) => j.id === id).active = active; return true; };
export const save = (id, body) => {
  const j = jobs.find((x) => x.id === id);
  if (j) Object.assign(j, j.builtIn ? { intervalMinutes: body.intervalMinutes, active: body.active } : body);
  else jobs.push({ ...body, id: Math.max(...jobs.map((x) => x.id)) + 1, lastRun: null, nextRun: null, lastStatus: null, builtIn: false });
  return j || jobs[jobs.length - 1];
};
export const remove = (id) => { jobs.splice(jobs.findIndex((j) => j.id === id), 1); return true; };

const ep = (id, role, kind, title, system, text, note = '', canTest = false, used = true) => ({ id, task: '', role, kind, title, system, text, note, canTest, used });
const NFA_DB = 'SQL Server demo-sql, database NFA';
const queue = ep('mail-queue', 'DESTINATION', 'SQL', 'Alert mails are put into NFA_COMMUNICATION', NFA_DB, 'EXEC CREATE_MAIL_TASK @NCM_ACTION, @NCM_DOCUMENT_NO, …');
const ENDPOINTS = {
  EMPLOYEE_SYNC: [
    ep('hr4u-changed', 'SOURCE', 'SQL', '1. Changed employees', 'MySQL demo-hr4u, database nintex_workflow', 'SELECT * FROM `employee_master` WHERE `updated_on` > CURRENT_DATE - INTERVAL @Days DAY', '@Days = 1 (EmployeeMaster:LookbackDays).', true),
    ep('oracle', 'SOURCE', 'API', 'Oracle HCM employee report', 'https://oracle.example.com/ReportService', 'POST https://oracle.example.com/ReportService\nSOAPAction: runDataModel\nAuthorization: Basic ***\n\n<soapenv:Envelope>…</soapenv:Envelope>', 'This job does not use the API; it reads HR4U by SQL. You can test the API here.', true, false),
    ep('mirror', 'DESTINATION', 'SQL', '4. Copy in dbo.employee_master', NFA_DB, 'MERGE [dbo].[employee_master] WITH (HOLDLOCK) AS T USING #EMP_STAGE AS S ON T.[employee_id] = S.[employee_id] WHEN MATCHED … THEN UPDATE SET … WHEN NOT MATCHED BY TARGET THEN INSERT …'),
    ep('user-update', 'DESTINATION', 'SQL', '5. Changed users in NFA_USER_MASTER', NFA_DB, 'UPDATE NFA_USER_MASTER SET NUM_USER_NAME = @Name, NUM_USER_MAIL = @Mail, … WHERE NUM_USER_ID = @Id', 'Only when a value is different.'),
    ep('error-file', 'DESTINATION', 'FILE', '7. Error file (CSV)', 'Log folder of the application, HR4U', '', 'Only when there are problems. Download it below the Run now button or in the run history.'),
  ],
  MAIL_DISPATCH: [ep('mail-waiting', 'SOURCE', 'SQL', 'Waiting mails', NFA_DB, 'SELECT TOP(200) … FROM NFA_COMMUNICATION WHERE NCM_SENT_FLAG = 0 ORDER BY NCM_CODE', '', true), ep('smtp', 'DESTINATION', 'SMTP', 'Mail server', 'smtp.example.com:25', 'From: Note For Approval')],
  SEPARATION_ALERTS: [ep('separating', 'SOURCE', 'SQL', 'Approvers who leave within 7 days, with pending NFAs', NFA_DB, 'SELECT … FROM NFA_USER_MASTER U JOIN …', '', true), queue],
  STUCK_NFA_ALERTS: [ep('stuck', 'SOURCE', 'SQL', 'NFAs that are pending with an inactive approver', NFA_DB, 'SELECT … FROM NFA_FOR_APPROVAL F JOIN …', '', true), queue],
  CLEAN_UP: [ep('sessions', 'DESTINATION', 'SQL', 'Expired sign-in sessions', NFA_DB, 'DELETE FROM NFA_REFRESH_TOKEN WHERE NRT_EXPIRES_UTC < DATEADD(DAY, -30, GETUTCDATE())')],
};
export const endpoints = (id) => jobs.find((j) => j.id === id).steps.flatMap((k) => ENDPOINTS[k].map((e) => ({ ...e, task: tasks.find((t) => t.key === k).title })));
export const testEndpoint = (id, endpoint) => {
  const e = endpoints(id).find((x) => x.id === endpoint);
  return { ok: true, request: e.text, response: e.kind === 'API' ? 'HTTP/1.1 200 OK\nContent-Type: text/xml\n\n<runDataModelResponse><reportBytes>… base64, 81,240 characters …</reportBytes></runDataModelResponse>' : 'OK, 2 row(s). The first 2 are shown.',
    durationMs: 640, total: 2, columns: ['Employee code', 'Name', 'E-mail'], rows: [['50231', 'DEMO USER', 'demo@example.com'], ['50232', 'DEMO USER 2', 'demo2@example.com']] };
};
export const errorFile = () => new Blob(['Employee code,Name,E-mail,Result,Field,HR4U value,Problem\r\n50231,DEMO USER,demo@example.com,Created,Line,KILN 9,Not found\r\n'], { type: 'text/csv' });
