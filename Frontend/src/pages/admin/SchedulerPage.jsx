import { Fragment, useCallback, useEffect, useRef, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import Modal from '../../components/common/Modal';
import JobEndpoints from '../../components/admin/JobEndpoints';
import FormField from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { LoadingBlock } from '../../components/common/Loader';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { schedulerService } from '../../services/schedulerService';

const STEP_UI = {
  WAITING: ['fa-regular fa-circle', 'text-body-secondary', 'Waiting'], RUNNING: ['fa-solid fa-spinner fa-spin', 'text-primary', 'Running'], DONE: ['fa-solid fa-circle-check', 'text-success', 'Done'],
  FAILED: ['fa-solid fa-circle-xmark', 'text-danger', 'Failed'], SKIPPED: ['fa-solid fa-circle-minus', 'text-body-secondary', 'Not needed'],
};
const RUN_UI = { RUNNING: ['bg-primary progress-bar-striped progress-bar-animated', 'Running'], DONE: ['bg-success', 'Completed'], FAILED: ['bg-danger', 'Failed'] };
const interval = (m) => (m % 1440 === 0 ? `${m / 1440} day${m === 1440 ? '' : 's'}` : m % 60 === 0 ? `${m / 60} hour${m === 60 ? '' : 's'}` : `${m} min`);
const seconds = (ms) => `${(Number(ms || 0) / 1000).toFixed(1)} s`;

/** Progress bar and steps of the running or last run of a job. */
function RunProgress({ run, onClose }) {
  const [bar, text] = RUN_UI[run.status] || RUN_UI.RUNNING;
  return (
    <div className="border rounded p-3">
      <div className="d-flex flex-wrap align-items-center gap-2 mb-2">
        <strong>{text}</strong>
        <span className="small text-body-secondary">started {run.startedOn} by {run.startedBy} · {seconds(run.durationMs)}</span>
        <strong className="ms-auto">{run.percent}%</strong>
        {run.status !== 'RUNNING' && <button type="button" className="btn-close btn-sm" aria-label="Hide progress" onClick={onClose} />}
      </div>
      <div className="progress" role="progressbar" aria-label={`Progress of ${run.name}`} aria-valuenow={run.percent} aria-valuemin={0} aria-valuemax={100} style={{ height: 10 }}>
        <div className={`progress-bar ${bar}`} style={{ width: `${run.percent}%` }} />
      </div>
      <ol className="nfa-run-steps">
        {run.steps.map((s, i) => {
          const [icon, tone, label] = STEP_UI[s.status] || STEP_UI.WAITING;
          return (
            <li key={`${s.title}-${i}`}>
              <i className={`${icon} ${tone}`} aria-hidden="true" />
              <span className={s.status === 'RUNNING' ? 'fw-semibold' : ''}>Step {i + 1} of {run.steps.length}: {s.title}</span>
              {s.message && <span className="text-body-secondary">– {s.message}</span>}
              <span className={`t ${tone}`}>{label}{s.status === 'RUNNING' && s.percent > 0 ? ` ${s.percent}%` : ''}{['DONE', 'FAILED'].includes(s.status) ? ` · ${seconds(s.durationMs)}` : ''}</span>
            </li>
          );
        })}
      </ol>
      {run.detail && run.status !== 'RUNNING' && <div className={`small mt-2 ${run.status === 'FAILED' ? 'text-danger' : 'text-body-secondary'}`} style={{ whiteSpace: 'pre-wrap' }}>{run.detail}</div>}
    </div>
  );
}

/** Error files (CSV) of a run. */
function ErrorFiles({ files, onDownload }) {
  return (files || []).map((f) => (
    <button key={f} type="button" className="btn btn-sm btn-outline-danger text-nowrap" title={f} aria-label={`Download error file ${f}`} onClick={() => onDownload(f)}>
      <i className="fa-solid fa-file-csv me-1" />Error log (CSV)
    </button>
  ));
}

const BLANK = { id: null, name: '', description: '', intervalMinutes: 60, active: true, steps: [], saving: false };

/**
 * In-app Scheduler (Administration). The built-in jobs can be enabled, disabled, run at once and get another interval;
 * own jobs chain the same tasks. While a job runs, its progress bar and steps are read every second.
 * An opened job shows its sources and destinations (SQL, API) and can test those that only read.
 * Every active job repeats after its interval;
 * a background worker in the API runs due jobs. No Windows Task Scheduler, no stored credentials.
 */
export default function SchedulerPage() {
  useDocumentTitle('Scheduler');
  const toast = useToast();
  const confirm = useConfirm();

  const [tasks, setTasks] = useState([]);
  const [jobs, setJobs] = useState({ loading: true, rows: [] });
  const [editor, setEditor] = useState(null);
  const [logs, setLogs] = useState(null); // { job, rows }
  const [busy, setBusy] = useState(null);
  const [runs, setRuns] = useState({}); // job id -> progress of its running or last run
  const timers = useRef({});

  const loadJobs = useCallback((quiet = false) => {
    if (!quiet) setJobs((s) => ({ ...s, loading: true }));
    return schedulerService.jobs().then((rows) => { const list = Array.isArray(rows) ? rows : []; setJobs({ loading: false, rows: list }); return list; })
      .catch((e) => { toast.error(e); setJobs((s) => ({ loading: false, rows: quiet ? s.rows : [] })); return []; });
  }, [toast]);

  // Reads the progress every second until the job has finished.
  const watch = useCallback((id) => {
    clearTimeout(timers.current[id]);
    let failures = 0;
    const next = async () => {
      let run = null;
      try { run = await schedulerService.progress(id); failures = 0; } catch { failures += 1; }
      if (!(id in timers.current)) return;   // page closed
      if (run) setRuns((r) => ({ ...r, [id]: run }));
      if (run?.status === 'RUNNING' || (failures > 0 && failures < 5)) { timers.current[id] = setTimeout(next, 1000); return; }
      delete timers.current[id];
      if (run?.status === 'DONE') toast.success(`${run.name} completed.`);
      else if (run?.status === 'FAILED') toast.error(`${run.name} failed. See the step below.`);
      else { setRuns((r) => { const n = { ...r }; delete n[id]; return n; }); toast.warning('The progress is not available any more. The result is in the run history.'); }
      loadJobs(true);
    };
    timers.current[id] = setTimeout(next, 500);
  }, [toast, loadJobs]);
  useEffect(() => { const t = timers; return () => { Object.values(t.current).forEach(clearTimeout); t.current = {}; }; }, []);

  useEffect(() => {
    schedulerService.tasks().then((t) => setTasks(Array.isArray(t) ? t : [])).catch(() => {});
    loadJobs().then((list) => list.filter((j) => j.running).forEach((j) => watch(j.id)));   // e.g. started by the schedule or a colleague
  }, [loadJobs, watch]);

  const taskTitle = (key) => tasks.find((t) => t.key === key)?.title || key;

  const openAdd = () => setEditor({ ...BLANK });
  const openEdit = (j) => setEditor({ id: j.id, name: j.name, description: j.description || '', builtIn: j.builtIn, intervalMinutes: j.intervalMinutes, active: j.active, steps: [...(j.steps || [])], saving: false });

  const addStep = (key) => { if (key) setEditor((e) => ({ ...e, steps: [...e.steps, key] })); };
  const removeStep = (i) => setEditor((e) => ({ ...e, steps: e.steps.filter((_, x) => x !== i) }));
  const moveStep = (i, dir) => setEditor((e) => {
    const j = i + dir; if (j < 0 || j >= e.steps.length) return e;
    const s = [...e.steps]; [s[i], s[j]] = [s[j], s[i]]; return { ...e, steps: s };
  });

  const save = async () => {
    if (!editor.name.trim()) { toast.warning('Please enter a job name.'); return; }
    if (editor.steps.length === 0) { toast.warning('Please add at least one task.'); return; }
    const body = { name: editor.name.trim(), description: editor.description.trim() || null, steps: editor.steps, intervalMinutes: Math.max(editor.builtIn ? 1 : 5, Number(editor.intervalMinutes) || 1), active: editor.active };
    setEditor((e) => ({ ...e, saving: true }));
    try {
      if (editor.id) await schedulerService.update(editor.id, body); else await schedulerService.create(body);
      toast.success(editor.id ? 'Job updated.' : 'Job created.');
      setEditor(null); loadJobs();
    } catch (e) { toast.error(e); setEditor((x) => ({ ...x, saving: false })); }
  };

  const runNow = async (j) => {
    setBusy(j.id);
    try { const run = await schedulerService.runNow(j.id); setRuns((r) => ({ ...r, [j.id]: run })); watch(j.id); }
    catch (e) { toast.error(e); if (e?.status === 409) watch(j.id); } finally { setBusy(null); }
  };
  const toggleActive = async (j) => {
    const active = !j.active;
    setJobs((s) => ({ ...s, rows: s.rows.map((x) => (x.id === j.id ? { ...x, active } : x)) }));
    try { await schedulerService.setActive(j.id, active); toast.success(`${j.name} is ${active ? 'enabled' : 'disabled'}.`); }
    catch (e) { toast.error(e); }
    loadJobs(true);
  };
  const remove = async (j) => {
    if (!(await confirm({ title: 'Delete job', message: `Delete "${j.name}" and its run history?`, confirmText: 'Delete', tone: 'danger' }))) return;
    try { await schedulerService.remove(j.id); toast.success('Job deleted.'); loadJobs(); } catch (e) { toast.error(e); }
  };
  const download = (name) => schedulerService.downloadErrors(name).catch((e) => toast.error(e));
  const openLogs = async (j) => {
    setLogs({ job: j, rows: null });
    try { setLogs({ job: j, rows: await schedulerService.logs(j.id) }); }
    catch (e) { toast.error(e); setLogs({ job: j, rows: [] }); }
  };

  const unselected = tasks.filter((t) => !editor?.steps.includes(t.key));

  return (
    <div className="container-fluid py-3">
      <PageHeader title="Scheduler" icon="fa-solid fa-clock"
        subtitle="Background jobs of the application: enable or disable them, or run them now and follow each step."
        actions={<button className="btn btn-primary btn-sm" onClick={openAdd}><i className="fa-solid fa-plus me-1" />New Job</button>} />

      <div className="nfa-card p-0">
        {jobs.loading ? <LoadingBlock rows={5} /> : jobs.rows.length === 0 ? (
          <div className="p-4 text-center text-body-secondary"><i className="fa-solid fa-clock fa-lg d-block mb-2" />No scheduled jobs yet.</div>
        ) : (
          <div className="table-responsive">
            <table className="table nfa-table align-middle mb-0">
              <thead><tr><th>Job</th><th>Every</th><th>Enabled</th><th>Last / next run</th><th className="text-end">Actions</th></tr></thead>
              <tbody>
                {jobs.rows.map((j) => {
                  const run = runs[j.id];
                  const running = run?.status === 'RUNNING';
                  return (
                    <Fragment key={j.id}>
                      <tr>
                        <td data-label="Job">
                          <div className="fw-semibold">{j.name}{j.builtIn && <span className="badge text-bg-light border ms-2">Built-in</span>}</div>
                          {j.description && <div className="small text-body-secondary">{j.description}</div>}
                          {!j.builtIn && <div className="mt-1">{(j.steps || []).map((s, i) => <span key={s} className="badge text-bg-light border me-1">{i + 1}. {taskTitle(s)}</span>)}</div>}
                        </td>
                        <td data-label="Every" className="small text-nowrap">{interval(j.intervalMinutes)}</td>
                        <td data-label="Enabled">
                          <div className="form-check form-switch mb-0">
                            <input type="checkbox" role="switch" className="form-check-input" checked={j.active} onChange={() => toggleActive(j)} aria-label={`${j.active ? 'Disable' : 'Enable'} ${j.name}`} />
                            <span className="small">{j.active ? 'Enabled' : 'Disabled'}</span>
                          </div>
                        </td>
                        <td data-label="Last / next run" className="small text-nowrap">
                          {j.lastRun || 'Not run yet'}{j.lastStatus && <span className={`badge ms-2 ${j.lastStatus === 'Success' ? 'text-bg-success' : 'text-bg-danger'}`}>{j.lastStatus}</span>}
                          <div className="text-body-secondary">{j.active ? `next: ${j.nextRun || 'within a minute'}` : 'no scheduled run'}</div>
                        </td>
                        <td className="text-end">
                          <div className="d-inline-flex gap-1 align-items-start">
                            <div className="d-flex flex-column gap-1">
                            <button type="button" className="btn btn-sm btn-primary text-nowrap" disabled={running || busy === j.id} onClick={() => runNow(j)}><i className={`${running || busy === j.id ? 'fa-solid fa-spinner fa-spin' : 'fa-solid fa-play'} me-1`} />{running ? 'Running' : 'Run now'}</button>
                            {!running && <ErrorFiles files={j.errorFiles} onDownload={download} />}
                            </div>
                            <button type="button" className="btn btn-sm btn-outline-secondary" title="Run history" aria-label={`Run history of ${j.name}`} onClick={() => openLogs(j)}><i className="fa-solid fa-list" /></button>
                            <button type="button" className="btn btn-sm btn-outline-secondary" title="Edit; source and destination" aria-label={`Edit ${j.name}`} onClick={() => openEdit(j)}><i className="fa-solid fa-pen" /></button>
                            {!j.builtIn && <button type="button" className="btn btn-sm btn-outline-danger" title="Delete" aria-label={`Delete ${j.name}`} onClick={() => remove(j)}><i className="fa-solid fa-trash-can" /></button>}
                          </div>
                        </td>
                      </tr>
                      {run && <tr><td colSpan={5}><RunProgress run={run} onClose={() => setRuns((r) => { const n = { ...r }; delete n[j.id]; return n; })} /></td></tr>}
                    </Fragment>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Editor */}
      {editor && (
        <Modal show onClose={() => setEditor(null)} size={editor.id ? 'xl' : 'lg'} icon="fa-solid fa-clock" title={editor.id ? `Edit job · ${editor.name}` : 'New Job'}
          footer={<>
            <button className="btn btn-light" onClick={() => setEditor(null)}>Cancel</button>
            <LoadingButton loading={editor.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton>
          </>}>
          <div className="row g-3">
            <div className="col-12 col-sm-8"><FormField label="Job name" required><input className="form-control" value={editor.name} disabled={editor.builtIn} onChange={(e) => setEditor((x) => ({ ...x, name: e.target.value }))} /></FormField></div>
            <div className="col-6 col-sm-4"><FormField label="Run every (minutes)" required><input type="number" min={editor.builtIn ? 1 : 5} max={43200} className="form-control" value={editor.intervalMinutes} onChange={(e) => setEditor((x) => ({ ...x, intervalMinutes: e.target.value }))} /></FormField></div>
            <div className="col-12"><FormField label="Description"><input className="form-control" value={editor.description} disabled={editor.builtIn} onChange={(e) => setEditor((x) => ({ ...x, description: e.target.value }))} /></FormField></div>
            {!editor.builtIn && <div className="col-12">
              <label className="form-label small fw-semibold">Tasks (run in this order)</label>
              {editor.steps.length === 0 ? <div className="small text-body-secondary mb-2">No tasks added yet.</div> : (
                <ol className="list-group list-group-numbered mb-2">
                  {editor.steps.map((s, i) => (
                    <li key={`${s}-${i}`} className="list-group-item d-flex justify-content-between align-items-center">
                      <span>{taskTitle(s)}</span>
                      <span className="d-inline-flex gap-1">
                        <button className="btn btn-sm btn-light" title="Up" disabled={i === 0} onClick={() => moveStep(i, -1)}><i className="fa-solid fa-arrow-up" /></button>
                        <button className="btn btn-sm btn-light" title="Down" disabled={i === editor.steps.length - 1} onClick={() => moveStep(i, 1)}><i className="fa-solid fa-arrow-down" /></button>
                        <button className="btn btn-sm btn-outline-danger" title="Remove" onClick={() => removeStep(i)}><i className="fa-solid fa-xmark" /></button>
                      </span>
                    </li>
                  ))}
                </ol>
              )}
              <div className="d-flex gap-2">
                <select className="form-select form-select-sm" value="" onChange={(e) => { addStep(e.target.value); e.target.value = ''; }}>
                  <option value="">+ Add a task…</option>
                  {unselected.map((t) => <option key={t.key} value={t.key} title={t.description}>{t.title}</option>)}
                </select>
              </div>
              {tasks.length > 0 && <p className="small text-body-secondary mt-2 mb-0"><i className="fa-solid fa-circle-info me-1" />{tasks.map((t) => t.title).join(' · ')}</p>}
            </div>}
            <div className="col-12">
              <div className="form-check form-switch">
                <input className="form-check-input" type="checkbox" id="jobActive" checked={editor.active} onChange={(e) => setEditor((x) => ({ ...x, active: e.target.checked }))} />
                <label className="form-check-label" htmlFor="jobActive">Enabled (runs on schedule)</label>
              </div>
            </div>
            {editor.id && <div className="col-12"><JobEndpoints key={editor.id} jobId={editor.id} /></div>}
          </div>
        </Modal>
      )}

      {/* Run history */}
      {logs && (
        <Modal show onClose={() => setLogs(null)} size="xl" icon="fa-solid fa-list" title={`Run history · ${logs.job.name}`}>
          {logs.rows === null ? <LoadingBlock rows={4} /> : logs.rows.length === 0 ? (
            <p className="text-body-secondary mb-0">No runs yet.</p>
          ) : (
            <div className="table-responsive">
              <table className="table table-sm align-middle mb-0">
                <thead><tr><th>When</th><th>Status</th><th>Detail</th><th>Error log</th><th className="text-end">ms</th></tr></thead>
                <tbody>
                  {logs.rows.map((l) => (
                    <tr key={l.id}>
                      <td className="small text-nowrap">{l.runAt}</td>
                      <td><span className={`badge ${l.status === 'Success' ? 'text-bg-success' : 'text-bg-danger'}`}>{l.status}</span></td>
                      <td className="small" style={{ whiteSpace: 'pre-wrap' }}>{l.detail}</td>
                      <td>{l.errorFiles?.length ? <ErrorFiles files={l.errorFiles} onDownload={download} /> : <span className="small text-body-secondary">None</span>}</td>
                      <td className="text-end small">{l.durationMs}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Modal>
      )}
    </div>
  );
}
