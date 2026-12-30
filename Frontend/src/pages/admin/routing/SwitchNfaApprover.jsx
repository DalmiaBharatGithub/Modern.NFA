import { useState } from 'react';
import FormField from '../../../components/common/FormField';
import LoadingButton from '../../../components/common/LoadingButton';
import { useToast } from '../../../context/ToastContext';
import { routingService } from '../../../services/routingService';

const STATUS = {
  PENDING: ['nfa-status-warning', 'Pending with the approver'], NOT_REACHED: ['nfa-status-info', 'Not reached yet'], APPROVED: ['nfa-status-success', 'Approved'],
  RETURNED: ['nfa-status-warning', 'Returned'], CLOSED: ['nfa-status-danger', 'Closed'],
};
const MAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** Changes the approver of one level of a running NFA: the level is pending with the present approver, or the NFA has not reached it yet. Only for administrators; others see the levels. */
export default function SwitchNfaApprover({ viewOnly = false }) {
  const toast = useToast();
  const [documentNo, setDocumentNo] = useState('');
  const [data, setData] = useState(null);
  const [edit, setEdit] = useState(null);   // { row, email, reason }
  const [busy, setBusy] = useState(null);

  const load = async (no) => { setEdit(null); setData(await routingService.nfaApprovers(no)); };
  const search = async (e) => {
    e?.preventDefault();
    if (!documentNo.trim()) { toast.warning('Please enter the NFA number.'); return; }
    setBusy('search');
    try { await load(documentNo); } catch (x) { setData(null); toast.error(x); } finally { setBusy(null); }
  };
  const save = async () => {
    const email = edit.email.trim(); const reason = edit.reason.trim();
    if (!MAIL.test(email)) { toast.warning('Please enter a valid e-mail address of the new approver.'); return; }
    if (!reason) { toast.warning('Please enter the reason of the change.'); return; }
    setBusy('save');
    try {
      const msg = await routingService.switchNfaApprover({ documentNo: data.documentNo, nfaId: edit.row.nfaId, presentApproverId: edit.row.approverId, newApproverEmail: email, reason });
      toast.success(msg || 'Approver changed.');
      await load(data.documentNo);
    } catch (x) { toast.error(x); } finally { setBusy(null); }
  };

  return (
    <div className="pt-3">
      <form className="row g-2 align-items-end" onSubmit={search}>
        <div className="col-12 col-md-6"><FormField label="NFA number" required htmlFor="sw-nfa"><input id="sw-nfa" className="form-control" maxLength={100} autoComplete="off" value={documentNo} onChange={(e) => setDocumentNo(e.target.value)} placeholder="Complete NFA number" /></FormField></div>
        <div className="col-auto"><LoadingButton type="submit" loading={busy === 'search'} icon="fa fa-search" className="btn btn-outline-primary">Search</LoadingButton></div>
      </form>

      {!data && <p className="small text-body-secondary mt-3 mb-0">Shows all approval levels of the NFA. A level can be given to another approver while it is pending, or while the NFA has not reached it. Approved levels and the release strategy itself stay as they are.{viewOnly && ' Only an administrator can make the change; you can view the levels.'}</p>}
      {data && (
        <div className="mt-3">
          <div className="mb-2"><strong>{data.documentNo}</strong>{data.creator ? <span className="text-body-secondary"> · {data.creator}</span> : null}<div className="small text-body-secondary">{data.proposalText}</div></div>
          {data.message && <div className="alert alert-info small py-2"><i className="fa-solid fa-circle-info me-1" />{data.message}</div>}
          <div className="table-responsive">
            <table className="table nfa-table align-middle mb-0">
              <thead><tr><th>Level</th><th>Approver</th><th>Status</th><th /></tr></thead>
              <tbody>
                {data.rows.map((r) => {
                  const [tone, text] = STATUS[r.status] || ['', r.status];
                  const open = edit?.row.nfaId === r.nfaId && edit.row.approverId === r.approverId;
                  return [
                    <tr key={`${r.nfaId}-${r.approverId}`} className={open ? 'table-active' : undefined}>
                      <td data-label="Level" className="text-nowrap"><span className="nfa-level">L-{String(r.level).padStart(2, '0')}</span></td>
                      <td data-label="Approver"><div className="fw-semibold">{r.approver}{!r.active && <span className="badge text-bg-danger ms-2">Inactive user</span>}</div><div className="small text-body-secondary text-break">{r.email}</div></td>
                      <td data-label="Status"><span className={`nfa-status ${tone}`}>{text}</span></td>
                      <td className="text-end">{r.canChange && !viewOnly && !open && <button type="button" className="btn btn-sm btn-outline-primary text-nowrap" onClick={() => setEdit({ row: r, email: '', reason: '' })}><i className="fa-solid fa-right-left me-1" />Change approver</button>}</td>
                    </tr>,
                    open && (
                      <tr key={`${r.nfaId}-${r.approverId}-edit`}><td colSpan={4}>
                        <div className="row g-2 align-items-end">
                          <div className="col-12 col-md-4"><FormField label="New approver e-mail" required htmlFor="sw-mail"><input id="sw-mail" type="email" className="form-control" autoFocus autoComplete="off" maxLength={100} value={edit.email} onChange={(e) => setEdit((x) => ({ ...x, email: e.target.value }))} /></FormField></div>
                          <div className="col-12 col-md-5"><FormField label="Reason" required htmlFor="sw-reason"><input id="sw-reason" className="form-control" maxLength={250} value={edit.reason} onChange={(e) => setEdit((x) => ({ ...x, reason: e.target.value }))} placeholder="Shown in the activity log" /></FormField></div>
                          <div className="col-auto"><LoadingButton loading={busy === 'save'} icon="fa-solid fa-check" className="btn btn-primary" onClick={save}>Change</LoadingButton></div>
                          <div className="col-auto"><button type="button" className="btn btn-light" onClick={() => setEdit(null)}>Cancel</button></div>
                        </div>
                      </td></tr>
                    ),
                  ];
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </div>
  );
}
