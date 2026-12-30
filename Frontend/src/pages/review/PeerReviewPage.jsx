import { useCallback, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import Modal from '../../components/common/Modal';
import PlainTextArea from '../../components/common/PlainTextArea';
import PlainText from '../../components/common/PlainText';
import LoadingButton from '../../components/common/LoadingButton';
import EmptyState from '../../components/common/EmptyState';
import StatusBadge from '../../components/common/StatusBadge';
import { LoadingBlock } from '../../components/common/Loader';
import ApprovalFilterPanel, { emptyApprovalFilters } from '../../components/nfa/ApprovalFilterPanel';
import ReportPreviewModal from '../../components/nfa/ReportPreviewModal';
import FilesModal from '../../components/nfa/FilesModal';
import { useToast } from '../../context/ToastContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { peerReviewService } from '../../services/peerReviewService';
import { reviewTextError, validateProposalSearch } from '../../utils/validators';
import { formatDateTime } from '../../utils/formatters';

const FILTERS = [
  { key: 9, label: 'All Reviews', icon: 'fas fa-globe' },
  { key: 1, label: 'Answered', icon: 'fas fa-check-circle' },
  { key: 0, label: 'Unanswered', icon: 'fas fa-times-circle' },
  { key: 2, label: 'Pre-Closed', icon: 'fas fa-clock' },
];
const TASK = { 0: ['Unanswered', 'warning'], 1: ['Answered', 'success'], 2: ['Pre-Closed', 'secondary'] };

/** Replaces mpReview.aspx – peer reviews / collaboration requests addressed to me. */
export default function PeerReviewPage({ kind }) {
  const isSme = kind === 1;
  useDocumentTitle(isSme ? 'SME Review' : 'Peer Review');
  const toast = useToast();
  // ?doc=…&q=… (notification or dashboard task) shows exactly that review; raised=1 = a review I asked for, with the answer.
  const [searchParams, setSearchParams] = useSearchParams();
  const deepDoc = searchParams.get('doc');
  const deepQuestion = searchParams.get('q');
  const [raised, setRaised] = useState(searchParams.get('raised') === '1');
  // ?status=unanswered&focus=… (notification bell): the Unanswered list with the new review marked and on top.
  const unanswered = searchParams.get('status') === 'unanswered';
  const focus = searchParams.get('focus') || '';
  const isFocus = (r) => focus !== '' && (focus === `${r.documentNo}|${r.questionId}` || focus === `${r.documentNo}|`);
  const [status, setStatus] = useState(unanswered ? 0 : 9);
  const [filters, setFilters] = useState(emptyApprovalFilters);
  const deepOpened = useRef('');
  const [showFilter, setShowFilter] = useState(false);
  const [state, setState] = useState({ loading: true, rows: [] });
  const [reply, setReply] = useState(null);
  const [printNo, setPrintNo] = useState(null);
  const [filesNo, setFilesNo] = useState(null);

  const load = useCallback(async (s = status, f = filters) => {
    const err = validateProposalSearch(f.proposal, 10);
    if (err) { toast.warning(err); return; }
    setState((x) => ({ ...x, loading: true }));
    try {
      const rows = await peerReviewService.mine(deepDoc ? 9 : s, deepDoc ? { documentNo: deepDoc, questionId: deepQuestion || undefined, kind: isSme ? 1 : 0, raised } : { ...f, kind: isSme ? 1 : 0, raised });
      setState({ loading: false, rows });
    } catch (e) { toast.error(e); setState({ loading: false, rows: [] }); }
  }, [status, filters, toast, isSme, raised, deepDoc, deepQuestion]);

  useEffect(() => { load(status); // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status, raised, deepDoc, deepQuestion]);
  // Another notification while this page is open: follow its direction (to me / requested by me).
  useEffect(() => { if (deepDoc) setRaised(searchParams.get('raised') === '1'); }, [deepDoc, deepQuestion, searchParams]);
  // A click in the bell while this page is open.
  useEffect(() => { if (unanswered) { setStatus(0); setRaised(false); } }, [unanswered, focus]);
  const showAll = () => setSearchParams({}, { replace: true });

  // Once the linked review is loaded, open the reply window (one time).
  useEffect(() => {
    const key = `${deepDoc}|${deepQuestion}`;
    if (!deepDoc || raised || deepOpened.current === key || state.loading) return;
    const row = state.rows.find((r) => String(r.documentNo) === String(deepDoc) && r.taskStatus === 0);
    if (row) { deepOpened.current = key; openReply(row); }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deepDoc, state.loading, state.rows]);

  const openReply = async (r) => {
    try {
      const chk = await peerReviewService.canReply(r.documentNo, r.questionId);
      if (!chk.allowed) { toast.warning(chk.reason || 'This review is not open for comments.'); return; }
      setReply({ row: r, text: '', saving: false });
    } catch (e) { toast.error(e); }
  };
  const sendReply = async () => {
    const err = reviewTextError(reply.text, 'review text');
    if (err) { toast.warning(err); return; }
    setReply((x) => ({ ...x, saving: true }));
    try { await peerReviewService.reply(reply.row.documentNo, reply.row.questionId, reply.text.trim()); toast.success('Your comments have been submitted.'); setReply(null); load(); }
    catch (e) { toast.error(e); setReply((x) => ({ ...x, saving: false })); }
  };

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon={isSme ? 'fa-solid fa-user-secret' : 'fa-solid fa-handshake-angle'} title={isSme ? 'SME Review' : 'Peer Review'} subtitle={isSme ? 'SME reviews where your expertise was sought' : 'Collaboration requests where your opinion was sought'} breadcrumb={['Approvals', isSme ? 'SME Review' : 'Peer Review']}
        actions={<button type="button" className={`btn ${showFilter ? 'btn-primary' : 'btn-outline-primary'}`} onClick={() => setShowFilter((s) => !s)}><i className="fa-solid fa-filter me-1" />Advance filter</button>} />

      <div className="nfa-segment mb-3" role="tablist">
        {FILTERS.map((f) => (
          <button key={f.key} type="button" role="tab" aria-selected={!deepDoc && status === f.key} className={`nfa-segment-btn ${!deepDoc && status === f.key ? 'active' : ''}`} onClick={() => { setStatus(f.key); if (deepDoc || unanswered) showAll(); }}>
            <i className={f.icon} /><span>{f.label}</span>
          </button>
        ))}
      </div>
      <div className="btn-group btn-group-sm mb-3" role="group" aria-label="Direction">
        {[[false, 'Addressed to me'], [true, 'Requested by me']].map(([v, label]) => (
          <button key={label} type="button" className={`btn ${raised === v ? 'btn-primary' : 'btn-outline-primary'}`} aria-pressed={raised === v} onClick={() => { setRaised(v); if (deepDoc || unanswered) showAll(); }}>{label}</button>
        ))}
      </div>
      {deepDoc && (
        <div className="alert alert-info d-flex flex-wrap align-items-center gap-2 py-2">
          <span><i className="fa-solid fa-circle-info me-1" />Showing <strong>{deepDoc}{deepQuestion ? `/${deepQuestion}` : ''}</strong></span>
          <button type="button" className="btn btn-sm btn-outline-primary ms-auto" onClick={showAll}>Show all reviews</button>
        </div>
      )}
      <ApprovalFilterPanel show={showFilter} value={filters} onChange={setFilters} onClose={() => setShowFilter(false)} onApply={() => { if (deepDoc) showAll(); else load(status, filters); setShowFilter(false); }} />

      {state.loading ? <LoadingBlock rows={4} /> : state.rows.length === 0 ? (
        <div className="card nfa-card"><EmptyState icon="fa-solid fa-handshake-angle" title={isSme ? 'No SME reviews' : 'No peer reviews'} message="There are no reviews for this selection." /></div>
      ) : (
        <div className="row g-3">
          {[...state.rows].sort((a, b) => Number(isFocus(b)) - Number(isFocus(a))).map((r) => {
            const [tLabel, tTone] = TASK[r.taskStatus] || ['-', 'secondary'];
            return (
              <div className="col-12 col-xxl-6" key={r.code}>
                <article className={`card nfa-card h-100 ${isFocus(r) ? 'border-primary border-2' : ''}`}>
                  <div className="card-header d-flex flex-wrap gap-2 align-items-center">
                    <strong>{r.documentNo}/{r.questionId}</strong>
                    <span className={`nfa-status nfa-status-${tTone}`}>{tLabel}</span>
                    <span className="ms-auto"><StatusBadge status={r.docStatus} /></span>
                  </div>
                  <div className="card-body">
                    <div className="small text-body-secondary mb-1"><i className="fa-solid fa-newspaper me-1" />Proposal</div>
                    <p className="fw-semibold">{r.proposal}</p>
                    <div className="row g-3">
                      <div className="col-12 col-md-6">
                        <div className="nfa-review-box">
                          <h6><i className="fa fa-user-secret me-2" />Initiator details</h6>
                          <div className="small"><strong>{r.initiator}</strong> · {formatDateTime(r.initiatedOn)}</div>
                          <PlainText text={r.initiatorComment} className="mt-2 small" />
                        </div>
                      </div>
                      <div className="col-12 col-md-6">
                        <div className="nfa-review-box">
                          <h6><i className="fa fa-user me-2" />Reviewer details</h6>
                          <div className="small"><strong>{r.reviewer}</strong> · {formatDateTime(r.reviewedOn)}</div>
                          {r.reviewerComment ? <PlainText text={r.reviewerComment} className="mt-2 small" /> : <div className="mt-2 small text-body-secondary fst-italic">{raised ? 'Awaiting the review' : 'Awaiting your comments'}</div>}
                        </div>
                      </div>
                    </div>
                  </div>
                  <div className="card-footer nfa-approval-actions">
                    {!raised && <button className="btn btn-sm btn-primary" disabled={r.taskStatus !== 0} onClick={() => openReply(r)}><i className="fa-solid fa-comment-dots me-1" />Comments</button>}
                    <button className="btn btn-sm btn-outline-secondary" onClick={() => setPrintNo(r.documentNo)}><i className="fa fa-print me-1" />Review</button>
                    <button className="btn btn-sm btn-outline-secondary" onClick={() => setFilesNo(r.documentNo)}><i className="fa fa-paperclip me-1" />Files</button>
                  </div>
                </article>
              </div>
            );
          })}
        </div>
      )}

      <Modal show={!!reply} onClose={() => setReply(null)} size="lg" icon="fa-solid fa-comment-dots" title={reply && reply.row.documentNo}
        footer={reply && <><button className="btn btn-light" onClick={() => setReply(null)}>Close</button><LoadingButton loading={reply.saving} icon="fa-solid fa-paper-plane" onClick={sendReply}>Submit</LoadingButton></>}>
        {reply && (
          <>
            <div className="nfa-review-box mb-3"><div className="small text-body-secondary mb-1">{reply.row.initiator} asked:</div><PlainText text={reply.row.initiatorComment} /></div>
            <PlainTextArea value={reply.text} onChange={(text) => setReply((x) => ({ ...x, text }))} placeholder="Please put your comments here" minHeight={200} />
            <div className="form-text">At least 10 characters and two words. Your review is saved only when you click Submit.</div>
          </>
        )}
      </Modal>
      <ReportPreviewModal documentNo={printNo} onClose={() => setPrintNo(null)} />
      <FilesModal documentNo={filesNo} onClose={() => setFilesNo(null)} />
    </div>
  );
}
