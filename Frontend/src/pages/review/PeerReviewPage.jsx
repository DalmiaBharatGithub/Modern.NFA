import { useCallback, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import Modal from '../../components/common/Modal';
import RichTextEditor from '../../components/common/RichTextEditor';
import SafeHtml from '../../components/common/SafeHtml';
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
import { validateProposalSearch } from '../../utils/validators';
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
  // A ?doc deep-link from the dashboard pending-tasks list lands on the Unanswered bucket for that review.
  const [searchParams] = useSearchParams();
  const deepDoc = searchParams.get('doc');
  const [status, setStatus] = useState(deepDoc ? 0 : 9);
  const [filters, setFilters] = useState(emptyApprovalFilters);
  const deepOpened = useRef(false);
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
      const rows = await peerReviewService.mine(s, { ...f, kind: isSme ? 1 : 0 });
      setState({ loading: false, rows });
      if (s === 9 && rows.length === 0) toast.info(isSme ? 'No SME review in your bucket' : 'No peer review in your bucket');
    } catch (e) { toast.error(e); setState({ loading: false, rows: [] }); }
  }, [status, filters, toast]);

  useEffect(() => { load(status); // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [status]);

  // Once the Unanswered rows are loaded, open the reply for the deep-linked document (one time).
  useEffect(() => {
    if (!deepDoc || deepOpened.current || state.loading) return;
    const row = state.rows.find((r) => String(r.documentNo) === String(deepDoc));
    if (row) { deepOpened.current = true; openReply(row); }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deepDoc, state.loading, state.rows]);

  const openReply = async (r) => {
    try {
      const chk = await peerReviewService.canReply(r.documentNo, r.questionId);
      if (!chk.allowed) { toast.warning(chk.reason || 'This review is not open for comments.'); return; }
      setReply({ row: r, text: '', saving: false, savedText: '', savedAt: 0, error: null });
    } catch (e) { toast.error(e); }
  };
  const sendReply = async () => {
    if (!reply.text.replace(/<[^>]*>/g, '').trim()) { toast.warning('Please put your comments here and try again.'); return; }
    // Already auto-saved with the same text — just close, no duplicate submit.
    if (reply.text === reply.savedText) { toast.success('Your comments have been submitted.'); setReply(null); load(); return; }
    setReply((x) => ({ ...x, saving: true }));
    try { await peerReviewService.reply(reply.row.documentNo, reply.row.questionId, reply.text); toast.success('Your comments have been submitted.'); setReply(null); load(); }
    catch (e) { toast.error(e); setReply((x) => ({ ...x, saving: false })); }
  };

  // Requirement 1: auto-submit the peer remark shortly after the user stops typing (debounced key handling),
  // so no separate Submit click is needed. Guards prevent duplicate/overlapping submissions.
  useEffect(() => {
    if (!reply || reply.saving) return;
    const plain = (reply.text || '').replace(/<[^>]*>/g, '').trim();
    if (!plain || reply.text === reply.savedText) return;
    const row = reply.row, text = reply.text;
    const t = setTimeout(async () => {
      setReply((x) => (x && x.row === row ? { ...x, saving: true, error: null } : x));
      try {
        await peerReviewService.reply(row.documentNo, row.questionId, text);
        setReply((x) => (x && x.row === row ? { ...x, saving: false, savedText: text, savedAt: Date.now() } : x));
      } catch (e) {
        setReply((x) => (x && x.row === row ? { ...x, saving: false, error: typeof e === 'string' ? e : 'Auto-save failed.' } : x));
      }
    }, 800);
    return () => clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [reply?.text]);

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon={isSme ? 'fa-solid fa-user-secret' : 'fa-solid fa-handshake-angle'} title={isSme ? 'SME Review' : 'Peer Review'} subtitle={isSme ? 'SME reviews where your expertise was sought' : 'Collaboration requests where your opinion was sought'} breadcrumb={['Approvals', isSme ? 'SME Review' : 'Peer Review']}
        actions={<button type="button" className={`btn ${showFilter ? 'btn-primary' : 'btn-outline-primary'}`} onClick={() => setShowFilter((s) => !s)}><i className="fa-solid fa-filter me-1" />Advance filter</button>} />

      <div className="nfa-segment mb-3" role="tablist">
        {FILTERS.map((f) => (
          <button key={f.key} type="button" role="tab" aria-selected={status === f.key} className={`nfa-segment-btn ${status === f.key ? 'active' : ''}`} onClick={() => setStatus(f.key)}>
            <i className={f.icon} /><span>{f.label}</span>
          </button>
        ))}
      </div>
      <ApprovalFilterPanel show={showFilter} value={filters} onChange={setFilters} onClose={() => setShowFilter(false)} onApply={() => { load(status, filters); setShowFilter(false); }} />

      {state.loading ? <LoadingBlock rows={4} /> : state.rows.length === 0 ? (
        <div className="card nfa-card"><EmptyState icon="fa-solid fa-handshake-angle" title="No peer reviews" message="No peer review in your bucket for this filter." /></div>
      ) : (
        <div className="row g-3">
          {state.rows.map((r) => {
            const [tLabel, tTone] = TASK[r.taskStatus] || ['-', 'secondary'];
            return (
              <div className="col-12 col-xxl-6" key={`${r.documentNo}-${r.questionId}`}>
                <article className="card nfa-card h-100">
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
                          <SafeHtml html={r.initiatorComment} className="mt-2 small" />
                        </div>
                      </div>
                      <div className="col-12 col-md-6">
                        <div className="nfa-review-box">
                          <h6><i className="fa fa-user me-2" />Reviewer details</h6>
                          <div className="small"><strong>{r.reviewer}</strong> · {formatDateTime(r.reviewedOn)}</div>
                          {r.reviewerComment ? <SafeHtml html={r.reviewerComment} className="mt-2 small" /> : <div className="mt-2 small text-body-secondary fst-italic">Awaiting your comments</div>}
                        </div>
                      </div>
                    </div>
                  </div>
                  <div className="card-footer nfa-approval-actions">
                    <button className="btn btn-sm btn-primary" disabled={r.taskStatus !== 0} onClick={() => openReply(r)}><i className="fa-solid fa-comment-dots me-1" />Comments</button>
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
            <div className="nfa-review-box mb-3"><div className="small text-body-secondary mb-1">{reply.row.initiator} asked:</div><SafeHtml html={reply.row.initiatorComment} /></div>
            <RichTextEditor value={reply.text} onChange={(text) => setReply((x) => ({ ...x, text }))} placeholder="Please put your comments here" minHeight={200} />
            <div className="small mt-2" aria-live="polite">
              {reply.error
                ? <span className="text-danger"><i className="fa-solid fa-triangle-exclamation me-1" />{reply.error}</span>
                : reply.saving
                  ? <span className="text-body-secondary"><i className="fa-solid fa-spinner fa-spin me-1" />Saving…</span>
                  : reply.text && reply.text === reply.savedText
                    ? <span className="text-success"><i className="fa-solid fa-check me-1" />Saved automatically. You can keep editing or close.</span>
                    : <span className="text-body-secondary"><i className="fa-regular fa-keyboard me-1" />Your remark saves automatically as you type.</span>}
            </div>
          </>
        )}
      </Modal>
      <ReportPreviewModal documentNo={printNo} onClose={() => setPrintNo(null)} />
      <FilesModal documentNo={filesNo} onClose={() => setFilesNo(null)} />
    </div>
  );
}
