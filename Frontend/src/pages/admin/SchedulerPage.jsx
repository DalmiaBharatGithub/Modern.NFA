import { useCallback, useEffect, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import Modal from '../../components/common/Modal';
import FormField from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import ActiveChip from '../../components/common/ActiveChip';
import { LoadingBlock } from '../../components/common/Loader';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { schedulerService } from '../../services/schedulerService';

const BLANK = { id: null, name: '', description: '', intervalMinutes: 60, active: true, steps: [], saving: false };

/**
 * In-app Scheduler (Administration). A job chains built-in server-side tasks and repeats every N minutes;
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

  const loadJobs = useCallback(() => {
    setJobs((s) => ({ ...s, loading: true }));
    schedulerService.jobs().then((rows) => setJobs({ loading: false, rows: Array.isArray(rows) ? rows : [] }))
      .catch((e) => { toast.error(e); setJobs({ loading: false, rows: [] }); });
  }, [toast]);

  useEffect(() => {
    schedulerService.tasks().then((t) => setTasks(Array.isArray(t) ? t : [])).catch(() => {});
    loadJobs();
  }, [loadJobs]);

  const taskTitle = (key) => tasks.find((t) => t.key === key)?.title || key;

  const openAdd = () => setEditor({ ...BLANK });
  const openEdit = (j) => setEditor({ id: j.id, name: j.name, description: j.description || '', intervalMinutes: j.intervalMinutes, active: j.active, steps: [...(j.steps || [])], saving: false });

  const addStep = (key) => { if (key) setEditor((e) => ({ ...e, steps: [...e.steps, key] })); };
  const removeStep = (i) => setEditor((e) => ({ ...e, steps: e.steps.filter((_, x) => x !== i) }));
  const moveStep = (i, dir) => setEditor((e) => {
    const j = i + dir; if (j < 0 || j >= e.steps.length) return e;
    const s = [...e.steps]; [s[i], s[j]] = [s[j], s[i]]; return { ...e, steps: s };
  });

  const save = async () => {
    if (!editor.name.trim()) { toast.warning('Please enter a job name.'); return; }
    if (editor.steps.length === 0) { toast.warning('Please add at least one task.'); return; }
    const body = { name: editor.name.trim(), description: editor.description.trim() || null, steps: editor.steps, intervalMinutes: Math.max(1, Number(editor.intervalMinutes) || 1), active: editor.active };
    setEditor((e) => ({ ...e, saving: true }));
    try {
      if (editor.id) await schedulerService.update(editor.id, body); else await schedulerService.create(body);
      toast.success(editor.id ? 'Job updated.' : 'Job created.');
      setEditor(null); loadJobs();
    } catch (e) { toast.error(e); setEditor((x) => ({ ...x, saving: false })); }
  };

  const runNow = async (j) => {
    setBusy(j.id);
    try { const detail = await schedulerService.runNow(j.id); toast.success(`${j.name} ran.`); openLogs(j); if (typeof detail === 'string' && detail) toast.info(detail.split('\n')[0]); loadJobs(); }
    catch (e) { toast.error(e); } finally { setBusy(null); }
  };
  const toggleActive = async (j) => {
    try { await schedulerService.setActive(j.id, !j.active); toast.success(j.active ? 'Deactivated.' : 'Activated.'); loadJobs(); }
    catch (e) { toast.error(e); }
  };
  const remove = async (j) => {
    if (!(await confirm({ title: 'Delete job', message: `Delete "${j.name}" and its run history?`, confirmText: 'Delete', tone: 'danger' }))) return;
    try { await schedulerService.remove(j.id); toast.success('Job deleted.'); loadJobs(); } catch (e) { toast.error(e); }
  };
  const openLogs = async (j) => {
    setLogs({ job: j, rows: null });
    try { setLogs({ job: j, rows: await schedulerService.logs(j.id) }); }
    catch (e) { toast.error(e); setLogs({ job: j, rows: [] }); }
  };

  const unselected = tasks.filter((t) => !editor?.steps.includes(t.key));

  return (
    <div className="container-fluid py-3">
      <PageHeader title="Scheduler" icon="fa-solid fa-clock"
        subtitle="Schedule built-in tasks to run inside the API on a repeat interval."
        actions={<button className="btn btn-primary btn-sm" onClick={openAdd}><i className="fa-solid fa-plus me-1" />New Job</button>} />

      <div className="nfa-card p-0">
        {jobs.loading ? <LoadingBlock rows={5} /> : jobs.rows.length === 0 ? (
          <div className="p-4 text-center text-body-secondary"><i className="fa-solid fa-clock fa-lg d-block mb-2" />No scheduled jobs yet.</div>
        ) : (
          <div className="table-responsive">
            <table className="table nfa-table align-middle mb-0">
              <thead><tr><th>Job</th><th>Tasks</th><th>Every</th><th>Status</th><th>Last / Next run</th><th className="text-end">Actions</th></tr></thead>
              <tbody>
                {jobs.rows.map((j) => (
                  <tr key={j.id}>
                    <td><div className="fw-semibold">{j.name}</div>{j.description && <div className="small text-body-secondary">{j.description}</div>}</td>
                    <td className="small">{(j.steps || []).map((s, i) => <span key={s} className="badge text-bg-light me-1">{i + 1}. {taskTitle(s)}</span>)}</td>
                    <td className="small">{j.intervalMinutes} min</td>
                    <td><ActiveChip active={j.active} />{j.lastStatus && <div className="small mt-1"><span className={`badge ${j.lastStatus === 'Success' ? 'text-bg-success' : 'text-bg-danger'}`}>{j.lastStatus}</span></div>}</td>
                    <td className="small text-body-secondary">{j.lastRun || '—'}<div>{j.active ? `next: ${j.nextRun || '—'}` : 'paused'}</div></td>
                    <td className="text-end">
                      <div className="d-inline-flex gap-1">
                        <button className="btn btn-sm btn-outline-primary" title="Run now" disabled={busy === j.id} onClick={() => runNow(j)}><i className={busy === j.id ? 'fa-solid fa-spinner fa-spin' : 'fa-solid fa-play'} /></button>
                        <button className="btn btn-sm btn-outline-secondary" title="Run history" onClick={() => openLogs(j)}><i className="fa-solid fa-list" /></button>
                        <button className="btn btn-sm btn-outline-secondary" title="Edit" onClick={() => openEdit(j)}><i className="fa-solid fa-pen" /></button>
                        <button className={`btn btn-sm ${j.active ? 'btn-outline-warning' : 'btn-outline-success'}`} title={j.active ? 'Deactivate' : 'Activate'} onClick={() => toggleActive(j)}><i className={`fa-solid ${j.active ? 'fa-pause' : 'fa-check'}`} /></button>
                        <button className="btn btn-sm btn-outline-danger" title="Delete" onClick={() => remove(j)}><i className="fa-solid fa-trash-can" /></button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Editor */}
      {editor && (
        <Modal show onClose={() => setEditor(null)} size="lg" icon="fa-solid fa-clock" title={editor.id ? 'Edit Job' : 'New Job'}
          footer={<>
            <button className="btn btn-light" onClick={() => setEditor(null)}>Cancel</button>
            <LoadingButton loading={editor.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton>
          </>}>
          <div className="row g-3">
            <div className="col-12 col-sm-8"><FormField label="Job name" required><input className="form-control" value={editor.name} onChange={(e) => setEditor((x) => ({ ...x, name: e.target.value }))} /></FormField></div>
            <div className="col-6 col-sm-4"><FormField label="Run every (minutes)" required><input type="number" min={1} className="form-control" value={editor.intervalMinutes} onChange={(e) => setEditor((x) => ({ ...x, intervalMinutes: e.target.value }))} /></FormField></div>
            <div className="col-12"><FormField label="Description"><input className="form-control" value={editor.description} onChange={(e) => setEditor((x) => ({ ...x, description: e.target.value }))} /></FormField></div>
            <div className="col-12">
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
            </div>
            <div className="col-12">
              <div className="form-check form-switch">
                <input className="form-check-input" type="checkbox" id="jobActive" checked={editor.active} onChange={(e) => setEditor((x) => ({ ...x, active: e.target.checked }))} />
                <label className="form-check-label" htmlFor="jobActive">Active (runs on schedule)</label>
              </div>
            </div>
          </div>
        </Modal>
      )}

      {/* Run history */}
      {logs && (
        <Modal show onClose={() => setLogs(null)} size="lg" icon="fa-solid fa-list" title={`Run history · ${logs.job.name}`}>
          {logs.rows === null ? <LoadingBlock rows={4} /> : logs.rows.length === 0 ? (
            <p className="text-body-secondary mb-0">No runs yet.</p>
          ) : (
            <div className="table-responsive">
              <table className="table table-sm align-middle mb-0">
                <thead><tr><th>When</th><th>Status</th><th>Detail</th><th className="text-end">ms</th></tr></thead>
                <tbody>
                  {logs.rows.map((l) => (
                    <tr key={l.id}>
                      <td className="small text-nowrap">{l.runAt}</td>
                      <td><span className={`badge ${l.status === 'Success' ? 'text-bg-success' : 'text-bg-danger'}`}>{l.status}</span></td>
                      <td className="small" style={{ whiteSpace: 'pre-wrap' }}>{l.detail}</td>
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
