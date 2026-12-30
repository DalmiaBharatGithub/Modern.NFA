import { useRef, useState } from 'react';
import Modal from '../../../components/common/Modal';
import DataTable from '../../../components/common/DataTable';
import LoadingButton from '../../../components/common/LoadingButton';
import { useToast } from '../../../context/ToastContext';
import { useConfirm } from '../../../context/ConfirmContext';
import { routingService } from '../../../services/routingService';
import { readRoutingUpload, exportTable } from '../../../utils/excel';
import { formatLacs } from '../../../utils/formatters';

/**
 * Release strategy Excel upload (Module 5): choose the filled template → every row is validated by the API (nothing saved)
 * → errors are listed with Excel row number, column and description → when the whole file is correct the user confirms
 * → all strategies are saved in one transaction (nothing is saved if any row fails).
 */
export default function RoutingUploadModal({ show, onClose, onSaved }) {
  const toast = useToast();
  const confirm = useConfirm();
  const input = useRef(null);
  const [state, setState] = useState({ step: 'pick', file: null, rows: [], result: null, busy: '', problem: '' });

  const reset = () => { setState({ step: 'pick', file: null, rows: [], result: null, busy: '', problem: '' }); if (input.current) input.current.value = ''; };
  const close = () => { reset(); onClose(); };

  const pick = async (file) => {
    if (!file) return;
    setState({ step: 'pick', file, rows: [], result: null, busy: 'read', problem: '' });
    try {
      const { rows, problems } = await readRoutingUpload(file);
      if (problems.length) { setState((s) => ({ ...s, busy: '', problem: problems[0] })); return; }
      setState((s) => ({ ...s, rows, busy: 'validate' }));
      const result = await routingService.uploadValidate(rows);
      setState((s) => ({ ...s, step: 'checked', result, busy: '' }));
      if (result.errors.length) toast.warning(`${result.errors.length} error(s) found. Correct the file and upload it again.`);
      else toast.success(`${result.validStrategies} release strateg(ies) ready to save.`);
    } catch (e) { toast.error(e); setState((s) => ({ ...s, busy: '', problem: `The file could not be checked: ${e?.message || 'unknown error'}${e?.status ? ` (HTTP ${e.status})` : ''}` })); }
  };

  const commit = async () => {
    const r = state.result;
    const n = (a) => r.strategies.filter((s) => s.valid && (s.action || 'New') === a).length;
    const parts = [n('New') && `${n('New')} new`, n('Update') && `${n('Update')} updated (levels replaced; old levels kept in Routing Logs)`, n('No change') && `${n('No change')} unchanged (skipped)`].filter(Boolean);
    if (!(await confirm({ title: 'Save uploaded release strategies', message: `Save from ${state.file.name}: ${parts.join(', ')}?`, confirmText: 'Save all', tone: 'primary' }))) return;
    setState((s) => ({ ...s, busy: 'commit' }));
    try {
      const done = await routingService.uploadCommit(state.rows);
      const updated = done.updatedRoutingIds || [];
      setState((s) => ({ ...s, step: 'saved', result: { ...s.result, createdRoutingIds: done.createdRoutingIds, updatedRoutingIds: updated }, busy: '' }));
      toast.success(done.createdRoutingIds.length + updated.length ? `${done.createdRoutingIds.length} created, ${updated.length} updated.` : 'No changes to save.');
      onSaved?.();
    } catch (e) {
      // the API re-validates; if something changed meanwhile it returns the errors and nothing is saved
      if (Array.isArray(e?.errors)) setState((s) => ({ ...s, step: 'checked', result: { ...s.result, errors: e.errors }, busy: '' }));
      else setState((s) => ({ ...s, busy: '' }));
      toast.error(e);
    }
  };

  const downloadErrors = () => exportTable({ fileName: 'Release_Strategy_Upload_Errors', sheetName: 'Errors',
    columns: ['Excel row', 'Column', 'Error'], rows: state.result.errors.map((e) => [e.row, e.column, e.message]) });

  const r = state.result;
  const canSave = state.step === 'checked' && r && r.errors.length === 0 && r.validStrategies > 0 && r.strategies.some((s) => s.valid && s.action !== 'No change');
  return (
    <Modal show={show} onClose={close} size="xl" icon="fa-regular fa-file-excel" title="Upload Release Strategies (Excel)" staticBackdrop={!!state.busy}
      footer={<>
        {state.step !== 'pick' && <button className="btn btn-light me-auto" onClick={reset} disabled={!!state.busy}><i className="fa-solid fa-rotate-left me-1" />Upload another file</button>}
        <button className="btn btn-light" onClick={close} disabled={state.busy === 'commit'}>Close</button>
        {state.step !== 'saved' && <LoadingButton loading={state.busy === 'commit'} icon="fa-regular fa-floppy-disk" onClick={commit} disabled={!canSave}>Confirm &amp; Save</LoadingButton>}
      </>}>
      {state.step === 'pick' && (
        <div className="nfa-upload-box text-center py-4">
          <i className="fa-regular fa-file-excel fa-2x text-success mb-2" />
          <p className="mb-2">Choose the filled <strong>Release Strategy template</strong> (.xlsx). Every row is checked first – nothing is saved until you confirm.</p>
          <input ref={input} type="file" accept=".xlsx" className="form-control mx-auto" style={{ maxWidth: 420 }} disabled={!!state.busy}
            onChange={(e) => { const f = e.target.files?.[0]; pick(f).finally(() => { if (input.current) input.current.value = ''; }); /* the same file can be chosen again after a correction */ }} aria-label="Release strategy Excel file" />
          {state.problem && <div className="alert alert-danger text-start small mt-3 mb-0" role="alert"><i className="fa-solid fa-triangle-exclamation me-1" />{state.file?.name}: {state.problem}</div>}
          {state.busy && <div className="small text-body-secondary mt-2"><span className="spinner-border spinner-border-sm me-2" />{state.busy === 'read' ? 'Reading the file…' : `Checking ${state.rows.length} row(s)…`}</div>}
        </div>
      )}

      {r && state.step !== 'pick' && (
        <>
          <div className="row g-2 mb-3">
            {[['File', state.file?.name], ['Rows', r.totalRows], ['Valid strategies', r.validStrategies], ['With errors', r.invalidStrategies], ['Errors', r.errors.length]].map(([k, v]) => (
              <div className="col-6 col-lg" key={k}><div className="nfa-kv"><span>{k}</span><strong className={k === 'Errors' && v ? 'text-danger' : ''}>{v}</strong></div></div>
            ))}
          </div>

          {state.step === 'saved' && (
            <div className="alert alert-success"><i className="fa-solid fa-circle-check me-1" />
              {r.createdRoutingIds.length > 0 && <>Created {r.createdRoutingIds.length}: <strong>{r.createdRoutingIds.join(', ')}</strong>. </>}
              {(r.updatedRoutingIds || []).length > 0 && <>Updated {r.updatedRoutingIds.length}: <strong>{r.updatedRoutingIds.join(', ')}</strong>. </>}
              {!r.createdRoutingIds.length && !(r.updatedRoutingIds || []).length && 'No changes – every strategy in the file is the same as saved.'}
            </div>
          )}

          {r.errors.length > 0 && (
            <>
              <div className="d-flex justify-content-between align-items-center mb-2">
                <div className="text-danger fw-semibold"><i className="fa-solid fa-triangle-exclamation me-1" />Nothing was saved. Correct these rows and upload the file again.</div>
                <button className="btn btn-sm btn-outline-success" onClick={downloadErrors}><i className="fa-regular fa-file-excel me-1" />Error report</button>
              </div>
              <DataTable rows={r.errors} rowKey={(e, i) => `${e.row}-${e.column}-${i}`} pageSize={10} dense
                columns={[
                  { key: 'row', header: 'Excel row', className: 'text-nowrap' },
                  { key: 'column', header: 'Column' },
                  { key: 'message', header: 'Error', render: (e) => <span className="text-danger">{e.message}</span> },
                ]} />
            </>
          )}

          {r.strategies.length > 0 && (
            <>
              <h6 className="text-uppercase small text-body-secondary mt-3 mb-2">Release strategies in the file</h6>
              <DataTable rows={r.strategies} rowKey={(s, i) => i} pageSize={8} searchable={false} dense
                columns={[
                  { key: 'combination', header: 'Combination', render: (s) => <><div className="fw-semibold">{s.business} · {s.ou}</div>
                    <div className="small text-body-secondary">{s.prGroup} · {s.documentType} · {s.budget}{s.line ? ` · Line ${s.line}` : ''}</div></> },
                  { key: 'levels', header: 'Levels', render: (s) => s.levels.map((l) => <div key={l.level} className="small">L{l.level}: {l.approver} ({formatLacs(l.amount)})</div>) },
                  { key: 'rows', header: 'Excel rows', render: (s) => s.rows.join(', ') },
                  { key: 'action', header: 'Action', render: (s) => (s.routingId ? <>{s.action || 'Update'}<div className="small text-body-secondary">ID {s.routingId}</div></> : 'New') },
                  { key: 'valid', header: 'Status', render: (s) => (s.valid
                    ? (s.action === 'No change' ? <span className="nfa-status"><i className="fa-solid fa-equals" />Unchanged</span>
                      : <span className="nfa-status nfa-status-success"><i className="fa-solid fa-check" />Ready</span>)
                    : <span className="nfa-status nfa-status-danger"><i className="fa-solid fa-xmark" />Errors</span>) },
                ]} />
            </>
          )}
        </>
      )}
    </Modal>
  );
}
