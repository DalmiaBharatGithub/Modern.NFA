import { useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import Modal from '../../components/common/Modal';
import CheckboxList from '../../components/common/CheckboxList';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import EmptyState from '../../components/common/EmptyState';
import StatusBadge from '../../components/common/StatusBadge';
import Pager from '../../components/common/Pager';
import ClarificationTab from '../../components/nfa/ClarificationTab';
import ReApproveModal from '../../components/nfa/ReApproveModal';
import { LoadingBlock } from '../../components/common/Loader';
import ApprovalFilterPanel, { emptyApprovalFilters } from '../../components/nfa/ApprovalFilterPanel';
import CustomApproverModal from '../../components/nfa/CustomApproverModal';
import ReportPreviewModal from '../../components/nfa/ReportPreviewModal';
import FilesModal from '../../components/nfa/FilesModal';
import ActivityLogTab from '../../components/nfa/ActivityLogTab';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { approvalService } from '../../services/approvalService';
import { CHANGED_EVENT } from '../../services/notificationStream';
import { nfaService } from '../../services/nfaService';
import { validateApprovalAction, validateCollaboration, validateProposalSearch, validateVendorAddress, sanitizeInteger } from '../../utils/validators';
import { formatDate, formatLacs } from '../../utils/formatters';
import { DOC_STATUS } from '../../utils/constants';

const BUCKETS = [
  { key: 'PENDING', label: 'Pending with me', icon: 'fa-solid fa-hourglass-half' },
  { key: 'APPROVED', label: 'Approved by me', icon: 'fa-solid fa-square-check' },
  { key: 'RETURNED', label: 'Returned by me', icon: 'fa-solid fa-square-caret-left' },
  { key: 'REJECTED', label: 'Rejected by me', icon: 'fa-solid fa-square-xmark' },
];
const PAGE_SIZE = 10;
const ACTION_UI = {
  Approve: { icon: 'fa-solid fa-square-check', btn: 'success', verb: 'approved' },
  Return: { icon: 'fa-solid fa-square-caret-left', btn: 'warning', verb: 'returned' },
  Reject: { icon: 'fa-solid fa-square-xmark', btn: 'danger', verb: 'rejected' },
};

function Field({ icon, label, children, wide }) {
  return (
    <div className={wide ? 'col-12' : 'col-6 col-md-4 col-xl-2'}>
      <div className="nfa-kv"><span><i className={`${icon} me-1`} />{label}</span><strong>{children}</strong></div>
    </div>
  );
}

/** Replaces nfaApproval.aspx (+ js_nfaApproval.js / appService.getDoc_Approvals). */
export default function NfaApprovalPage() {
  useDocumentTitle('NFA Approval');
  const { user } = useAuth();
  const toast = useToast();
  const confirm = useConfirm();
  const [bucket, setBucket] = useState('PENDING');
  const [filters, setFilters] = useState(emptyApprovalFilters);
  const [showFilter, setShowFilter] = useState(false);
  const [state, setState] = useState({ loading: true, rows: [] });
  const [reviewed, setReviewed] = useState(() => new Set());
  const [buttons, setButtons] = useState(null); // ids of the buttons the user may use; null while they are read

  const [action, setAction] = useState(null); // { type, row, users, returnTo, remarks, saving }
  const [collab, setCollab] = useState(null); // { row, kind: 'Collaboration'|'SME', users, options, remark, saving }
  const [tsm, setTsm] = useState(null);
  const [forwardRow, setForwardRow] = useState(null);
  const [printNo, setPrintNo] = useState(null);
  const [filesNo, setFilesNo] = useState(null);
  const [activityNo, setActivityNo] = useState(null);
  const [clarify, setClarify] = useState(null); // { documentNo, loading, rows } – Return Log of a document
  const [reApprove, setReApprove] = useState(null); // returned row that is answered and approved again
  const [page, setPage] = useState(1);
  // Opened from a notification or a dashboard task: ?doc=… shows exactly that document, whatever its bucket.
  const [searchParams, setSearchParams] = useSearchParams();
  const deepDoc = searchParams.get('doc');

  const load = useCallback(async (b = bucket, f = filters) => {
    const err = validateProposalSearch(f.proposal, 10);
    if (err) { toast.warning(err); return; }
    setState((s) => ({ ...s, loading: true }));
    try {
      const rows = await approvalService.search(deepDoc ? { bucket: 'SEARCH', documentNo: deepDoc } : { bucket: b, ...f });
      setState({ loading: false, rows });
    }
    catch (e) { toast.error(e); setState({ loading: false, rows: [] }); }
  }, [bucket, filters, toast, deepDoc]);

  useEffect(() => { setPage(1); load(bucket); // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [bucket, deepDoc]);
  useEffect(() => {
    let live = true;
    approvalService.buttons().then((b) => live && setButtons(new Set(b))).catch((e) => { if (live) { toast.error(e); setButtons(new Set()); } });
    return () => { live = false; };
  }, [toast, user?.userId]);
  const can = (b) => !!buttons?.has(`nfaApproval-${b}`);

  // Real time: a new activity refreshes the list quietly, but never while a window is open.
  const windowOpen = !!(action || collab || tsm || forwardRow || printNo || filesNo || activityNo || clarify || reApprove || showFilter);
  useEffect(() => {
    if (windowOpen) return undefined;
    let live = true;
    const refresh = () => approvalService.search(deepDoc ? { bucket: 'SEARCH', documentNo: deepDoc } : { bucket, ...filters })
      .then((rows) => { if (live) setState((s) => (s.loading ? s : { loading: false, rows })); }).catch(() => {});
    window.addEventListener(CHANGED_EVENT, refresh);
    return () => { live = false; window.removeEventListener(CHANGED_EVENT, refresh); };
  }, [windowOpen, bucket, filters, deepDoc]);

  const showAll = () => setSearchParams({}, { replace: true });

  const lastPage = Math.max(1, Math.ceil(state.rows.length / PAGE_SIZE));
  const currentPage = Math.min(page, lastPage);   // the last document of the last page may just have been approved
  const pageRows = state.rows.slice((currentPage - 1) * PAGE_SIZE, currentPage * PAGE_SIZE);
  const goTo = (n) => { setPage(n); window.scrollTo({ top: 0, behavior: 'smooth' }); };

  const openClarification = async (documentNo) => {
    setClarify({ documentNo, loading: true, rows: [] });
    try { const rows = await nfaService.returnLog(documentNo); setClarify((c) => c && { ...c, loading: false, rows }); }
    catch (e) { toast.error(e); setClarify(null); }
  };

  const review = (row) => { setReviewed((s) => new Set(s).add(row.documentNo)); setPrintNo(row.documentNo); };
  // Without the Review button the document cannot be opened here, so it cannot be required either.
  const needsReview = (row) => row.initials === 'CC' && can('review') && !reviewed.has(row.documentNo);

  const openAction = async (type, row) => {
    if (needsReview(row)) { toast.warning('Please review the document and try again'); return; }
    setAction({ type, row, users: [], returnTo: '', remarks: '', saving: false });
    if (type === 'Return') {
      try { const users = await approvalService.returnUsers(row.nfaId); setAction((a) => a && { ...a, users }); } catch (e) { toast.error(e); }
    }
  };

  const executeAction = async () => {
    const err = validateApprovalAction(action.type, action.remarks, action.returnTo);
    if (err) { toast.warning(err); return; }
    if (action.type !== 'Approve' && !(await confirm({ title: `${action.type} NFA`, message: `${action.type} ${action.row.documentNo}? This action cannot be undone.`, confirmText: action.type }))) return;
    setAction((a) => ({ ...a, saving: true }));
    try {
      const body = { documentNo: action.row.documentNo, remarks: action.remarks.trim(), returnToUserId: action.returnTo || null };
      if (action.type === 'Approve') await approvalService.approve(action.row.nfaId, body);
      if (action.type === 'Return') await approvalService.return(action.row.nfaId, body);
      if (action.type === 'Reject') await approvalService.reject(action.row.nfaId, body);
      toast.success(`${action.row.documentNo} ${ACTION_UI[action.type].verb} successfully.`);
      setAction(null); load();
    } catch (e) { toast.error(e); setAction((a) => ({ ...a, saving: false })); }
  };

  const openCollab = async (row, kind) => {
    setCollab({ row, kind, users: [], options: [], remark: '', saving: false });
    try { const options = await approvalService.collaborators({ business: row.businessId, ou: row.ouCode, documentNo: row.documentNo, kind }); setCollab((c) => c && { ...c, options }); }
    catch (e) { toast.error(e); }
  };
  const sendCollab = async () => {
    const err = validateCollaboration({ remark: collab.remark, users: collab.users, userId: user?.userId, documentNo: collab.row.documentNo });
    if (err) { toast.warning(err); return; }
    setCollab((c) => ({ ...c, saving: true }));
    try {
      const msg = await approvalService.collaborate({ documentNo: collab.row.documentNo, userIds: collab.users, remark: collab.remark.trim(), kind: collab.kind });
      toast.success(msg || 'Request sent.'); setCollab(null);
    } catch (e) { toast.error(e); setCollab((c) => ({ ...c, saving: false })); }
  };

  const openTsm = async (row) => {
    setTsm({ row, loading: true, v: {} });
    try { const v = await approvalService.vendorAddress(row.documentNo); setTsm({ row, loading: false, v }); } catch (e) { toast.error(e); setTsm(null); }
  };
  const saveTsm = async () => {
    const err = validateVendorAddress({ ...tsm.v, documentNo: tsm.row.documentNo });
    if (err) { toast.warning(err); return; }
    setTsm((t) => ({ ...t, saving: true }));
    try { toast.success(await approvalService.updateVendorAddress(tsm.row.documentNo, tsm.v)); setTsm(null); }
    catch (e) { toast.error(e); setTsm((t) => ({ ...t, saving: false })); }
  };
  const setV = (k, fn = (x) => x) => (e) => setTsm((t) => ({ ...t, v: { ...t.v, [k]: fn(e.target.value) } }));

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-square-check" title="NFA Approval" subtitle="Review and action NFAs routed to you" breadcrumb={['Approvals', 'NFA Approval']}
        actions={<button type="button" className={`btn ${showFilter ? 'btn-primary' : 'btn-outline-primary'}`} onClick={() => setShowFilter((s) => !s)}><i className="fa-solid fa-filter me-1" />Advance filter</button>} />

      <div className="nfa-segment mb-3" role="tablist">
        {BUCKETS.map((b) => (
          <button key={b.key} type="button" role="tab" aria-selected={!deepDoc && bucket === b.key} className={`nfa-segment-btn ${!deepDoc && bucket === b.key ? 'active' : ''}`} onClick={() => { setBucket(b.key); setShowFilter(false); if (deepDoc) showAll(); }}>
            <i className={b.icon} /><span>{b.label}</span>
          </button>
        ))}
      </div>

      <ApprovalFilterPanel show={showFilter} value={filters} onChange={setFilters} onClose={() => setShowFilter(false)} onApply={() => { setPage(1); if (deepDoc) showAll(); else load(bucket, filters); setShowFilter(false); }} />
      {deepDoc && (
        <div className="alert alert-info d-flex flex-wrap align-items-center gap-2 py-2">
          <span><i className="fa-solid fa-circle-info me-1" />Showing <strong>{deepDoc}</strong>{!state.loading && (state.rows.length === 0 ? ' – it is not waiting for you and you have not acted on it yet.' : state.rows.some((r) => r.bucket === 'PENDING') ? ' – waiting for your decision.' : ' – no action is needed from you now.')}</span>
          <button type="button" className="btn btn-sm btn-outline-primary ms-auto" onClick={showAll}>Show all documents</button>
        </div>
      )}

      {state.loading ? <LoadingBlock rows={5} /> : state.rows.length === 0 ? (
        <div className="card nfa-card"><EmptyState icon="fa-solid fa-inbox" title={bucket === 'PENDING' && !deepDoc ? 'You are all caught up!' : 'No documents found'} message="There are no NFAs in this bucket for the selected filters." /></div>
      ) : pageRows.map((r) => {
        const pending = r.bucket === 'PENDING';
        const returned = pending && Number(r.changeMode) > 0;   // an approver above returned it to me
        return (
          <article key={r.nfaId} className={`card nfa-card nfa-approval-card mb-3 ${returned ? 'is-returned' : pending ? 'is-pending' : r.bucket === 'RETURNED' ? 'is-returned' : r.status === 5 ? 'is-rejected' : 'is-approved'}`}>
            <div className="card-header d-flex flex-wrap align-items-center gap-2">
              <i className="fa-solid fa-laptop-file text-primary" />
              <strong className="me-2">{r.documentNo}</strong>
              <StatusBadge status={returned || r.bucket === 'RETURNED' ? DOC_STATUS.RETURNED : r.status} />
              {reviewed.has(r.documentNo) && <span className="badge text-bg-light border"><i className="fa-regular fa-eye me-1" />Reviewed</span>}
              <span className="ms-auto small text-body-secondary">{r.docTypeName}</span>
            </div>
            <div className="card-body">
              <div className="row g-2">
                <Field icon="fa fa-folder" label="NFA Type">{r.nfaTypeName}</Field>
                {r.initials === 'CC' && r.quantity
                  ? <Field icon="fa-solid fa-indian-rupee-sign" label="Cost (Lacs) | Qty (MT)">{formatLacs(r.cost)} | {r.quantity}</Field>
                  : <Field icon="fa-solid fa-indian-rupee-sign" label="Cost (Lacs)">{formatLacs(r.cost)}</Field>}
                <Field icon="fa-solid fa-money-bill-wheat" label="Financial Year">{r.financialYear}</Field>
                <Field icon="fa-solid fa-calendar-days" label="Date">{formatDate(r.createdOn)}</Field>
                <Field icon="fa fa-user-circle" label="NFA Owner">{r.owner}</Field>
                <Field icon="fa-solid fa-business-time" label="Business">{r.business}</Field>
                <Field icon="fa-solid fa-building-flag" label="Operating Unit">{r.ouName}</Field>
                <Field icon="fa-solid fa-sitemap" label="Department">{r.deptName}</Field>
                <Field icon="fa fa-clock" label="With You">{pending ? `${r.withYouDays} day(s)` : '-'}</Field>
                <Field icon="fa-solid fa-newspaper" label="Proposal" wide><span className="fw-normal">{r.proposalText}</span></Field>
              </div>
            </div>
            <div className="card-footer nfa-approval-actions">
              {returned && can('reapprove') && <button className="btn btn-sm btn-success" onClick={() => { if (needsReview(r)) { toast.warning('Please review the document and try again'); return; } setReApprove(r); }}><i className="fa-solid fa-reply me-1" />Re-Approve</button>}
              {pending && !returned && (r.hrRepresentation
                ? can('forward') && <button className="btn btn-sm btn-primary" onClick={() => { if (needsReview(r)) { toast.warning('Please review the document and try again'); return; } setForwardRow(r); }}><i className="fas fa-forward me-1" />Forward</button>
                : can('approve') && <button className="btn btn-sm btn-success" onClick={() => openAction('Approve', r)}><i className="fa-solid fa-square-check me-1" />Approve</button>)}
              {pending && can('return') && <button className="btn btn-sm btn-warning" onClick={() => openAction('Return', r)}><i className="fa-solid fa-square-caret-left me-1" />Return</button>}
              {pending && can('reject') && <button className="btn btn-sm btn-danger" onClick={() => openAction('Reject', r)}><i className="fa-solid fa-square-xmark me-1" />Reject</button>}
              {can('review') && <button className="btn btn-sm btn-outline-secondary" onClick={() => review(r)}><i className="fa fa-print me-1" />Review</button>}
              {can('activity') && <button className="btn btn-sm btn-outline-secondary" onClick={() => setActivityNo(r.documentNo)}><i className="fa-solid fa-clock-rotate-left me-1" />Activity</button>}
              {can('clarification') && <button className="btn btn-sm btn-outline-secondary" onClick={() => openClarification(r.documentNo)}><i className="fa-regular fa-circle-question me-1" />Clarification</button>}
              {r.attachments > 0 && can('files') && <button className="btn btn-sm btn-outline-secondary" onClick={() => setFilesNo(r.documentNo)}><i className="fa fa-paperclip me-1" />Files</button>}
              {pending && can('collaboration') && <button className="btn btn-sm btn-outline-primary" onClick={() => openCollab(r, 'Collaboration')}><i className="fa-solid fa-handshake-angle me-1" />Collaboration</button>}
              {pending && can('sme') && <button className="btn btn-sm btn-outline-primary" onClick={() => openCollab(r, 'SME')}><i className="fa-solid fa-user-secret me-1" />SME Review</button>}
              {pending && r.tsmEnabled && can('tsm') && <button className="btn btn-sm btn-outline-primary" onClick={() => openTsm(r)}><i className="fa-solid fa-user-tie me-1" />TSM</button>}
            </div>
          </article>
        );
      })}
      {!state.loading && <Pager page={currentPage} pageSize={PAGE_SIZE} total={state.rows.length} onChange={goTo} />}

      <ReApproveModal row={reApprove} onClose={() => setReApprove(null)} onDone={() => { setReApprove(null); load(); }} />

      {/* Approve / Return / Reject */}
      <Modal show={!!action} onClose={() => setAction(null)} size="lg" icon={action && ACTION_UI[action.type].icon} title={action && `${action.type} · ${action.row.documentNo}`}
        footer={action && <>
          <button className="btn btn-light" onClick={() => setAction(null)}>Close</button>
          <LoadingButton loading={action.saving} icon={ACTION_UI[action.type].icon} className={`btn btn-${ACTION_UI[action.type].btn}`} onClick={executeAction}>{action.type}</LoadingButton>
        </>}>
        {action && (
          <>
            <div className="row g-2 mb-3">
              {[['NFA Type', action.row.docTypeName], ['NFA Number', action.row.documentNo], ['Cost (Lacs)', formatLacs(action.row.cost)], ['Year', action.row.financialYear], ['Created', formatDate(action.row.createdOn)],
                ['Created By', action.row.owner], ['Business', action.row.business], ['Operating Unit', action.row.ouName], ['Department', action.row.deptName], ['Received', formatDate(action.row.receivedOn)]]
                .map(([k, v]) => <div className="col-6 col-md-4" key={k}><div className="nfa-kv"><span>{k}</span><strong>{v}</strong></div></div>)}
              <div className="col-12"><div className="nfa-kv"><span>Proposal</span><strong className="fw-normal">{action.row.proposalText}</strong></div></div>
            </div>
            {action.type === 'Return' && (
              <FormField label="Return to" required htmlFor="retUser" className="mb-3">
                <SelectInput id="retUser" value={action.returnTo} onChange={(v) => setAction((a) => ({ ...a, returnTo: v }))} options={action.users} placeholder="Select user" />
              </FormField>
            )}
            <FormField label="Remarks" required={action.type !== 'Approve'} htmlFor="remarks" counter={`${action.remarks.length}/1000`}>
              <textarea id="remarks" className="form-control" rows={4} maxLength={1000} value={action.remarks} onChange={(e) => setAction((a) => ({ ...a, remarks: e.target.value }))} placeholder="Enter your comments" />
            </FormField>
          </>
        )}
      </Modal>

      {/* Collaboration / SME (peer review) — enlarged for easier reviewer selection */}
      <Modal show={!!collab} onClose={() => setCollab(null)} size="lg" icon="fa-solid fa-handshake-angle" title={collab && `${collab.kind === 'SME' ? 'SME Review' : 'Collaboration'} · ${collab.row.documentNo}`}
        footer={collab && <><button className="btn btn-light" onClick={() => setCollab(null)}>Close</button><LoadingButton loading={collab.saving} icon="fa-solid fa-paper-plane" onClick={sendCollab}>Send</LoadingButton></>}>
        {collab && (
          <>
            <FormField required className="mb-3"
              label={`Recipients${collab.users.length ? ' : ' + collab.options.filter((o) => collab.users.map(String).includes(String(o.value))).map((o) => o.label).join(', ') : ''}`}>
              <CheckboxList options={collab.options} value={collab.users} onChange={(users) => setCollab((c) => ({ ...c, users }))} height={200} placeholder="No reviewers available" />
            </FormField>
            <FormField label="Comments" required><textarea className="form-control" rows={4} maxLength={1000} value={collab.remark} onChange={(e) => setCollab((c) => ({ ...c, remark: e.target.value }))} placeholder="What would you like them to review?" /></FormField>
          </>
        )}
      </Modal>

      {/* TSM dealer address */}
      <Modal show={!!tsm} onClose={() => setTsm(null)} size="lg" icon="fa-solid fa-user-tie" title={tsm && `Dealer address · ${tsm.row.documentNo}`}
        footer={tsm && <><button className="btn btn-light" onClick={() => setTsm(null)}>Close</button><LoadingButton loading={tsm.saving} icon="fa-regular fa-floppy-disk" onClick={saveTsm} disabled={tsm.loading}>Update</LoadingButton></>}>
        {tsm && (tsm.loading ? <LoadingBlock rows={4} /> : (
          <div className="row g-3">
            <div className="col-12"><FormField label="Dealer name" required><input className="form-control" value={tsm.v.vendor || ''} onChange={setV('vendor')} placeholder="Dealer Name" /></FormField></div>
            <div className="col-md-6"><FormField label="Address line 1" required><input className="form-control" value={tsm.v.address1 || ''} onChange={setV('address1')} placeholder="Dealer Address" /></FormField></div>
            <div className="col-md-6"><FormField label="Address line 2"><input className="form-control" value={tsm.v.address2 || ''} onChange={setV('address2')} placeholder="Dealer Address" /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="City" required><input className="form-control" value={tsm.v.city || ''} onChange={setV('city')} placeholder="City" /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="District"><input className="form-control" value={tsm.v.district || ''} onChange={setV('district')} placeholder="District" /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="State"><input className="form-control" value={tsm.v.state || ''} onChange={setV('state')} placeholder="State" /></FormField></div>
            <div className="col-6 col-md-3"><FormField label="Pincode" required><input className="form-control" inputMode="numeric" maxLength={6} value={tsm.v.pincode || ''} onChange={setV('pincode', (x) => sanitizeInteger(x, 6))} placeholder="Pincode" /></FormField></div>
            <div className="col-md-8"><FormField label="E-mail"><input type="email" className="form-control" value={tsm.v.email || ''} onChange={setV('email')} placeholder="eMail Address" /></FormField></div>
            <div className="col-md-4"><FormField label="Mobile"><input className="form-control" inputMode="numeric" maxLength={10} value={tsm.v.mobile || ''} onChange={setV('mobile', (x) => sanitizeInteger(x, 10))} placeholder="Mobile Number" /></FormField></div>
          </div>
        ))}
      </Modal>

      <CustomApproverModal show={!!forwardRow} onClose={() => setForwardRow(null)} title={`Forward NFA · ${forwardRow?.documentNo || ''}`} docType="14"
        loadCandidates={() => approvalService.forwardCandidates({ documentNo: forwardRow?.documentNo })}
        onConfirm={async (list) => { await approvalService.forward(forwardRow.nfaId, list); toast.success('NFA forwarded successfully'); load(); }} />
      <Modal show={!!clarify} onClose={() => setClarify(null)} size="lg" icon="fa-regular fa-circle-question" title={clarify && `Clarification · ${clarify.documentNo}`}
        footer={<button className="btn btn-light" onClick={() => setClarify(null)}>Close</button>}>
        {clarify && <ClarificationTab rows={clarify.rows} loading={clarify.loading} />}
      </Modal>
      {/* Activity log / workflow history — visible to every approver in the chain */}
      <Modal show={!!activityNo} onClose={() => setActivityNo(null)} size="lg" scrollable icon="fa-solid fa-clock-rotate-left" title={activityNo ? `Activity log · ${activityNo}` : ''}
        footer={<button className="btn btn-light" onClick={() => setActivityNo(null)}>Close</button>}>
        {activityNo && <ActivityLogTab documentNo={activityNo} />}
      </Modal>
      <ReportPreviewModal documentNo={printNo} onClose={() => setPrintNo(null)} />
      <FilesModal documentNo={filesNo} onClose={() => setFilesNo(null)} />
    </div>
  );
}
