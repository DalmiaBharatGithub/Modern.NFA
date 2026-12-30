import { useState, useEffect } from 'react';
import Modal from '../common/Modal';
import PlainTextArea from '../common/PlainTextArea';
import LoadingButton from '../common/LoadingButton';
import ReturnChainPicker, { defaultReceiver } from './ReturnChainPicker';
import { useToast } from '../../context/ToastContext';
import { nfaService } from '../../services/nfaService';
import { reviewTextError } from '../../utils/validators';

const STATUS_UI = {
  'Complete': { tone: 'success', icon: 'fa-circle-check' },
  'Partially Complete': { tone: 'warning', icon: 'fa-circle-half-stroke' },
  'Incomplete': { tone: 'danger', icon: 'fa-circle-exclamation' },
};
const plain = (html) => (html || '').replace(/<[^>]*>/g, ' ').replace(/&nbsp;/g, ' ').trim();

/**
 * onSubmit(text, approverId) – approverId = receiver chosen in the return chain (default: the approver who started it).
 * Reply to approver when re-submitting a returned NFA (reply_DIVCP / Return_Process_Approval).
 * Requirement 4: an advisory AI/heuristic check of the response against the clarification is offered before
 * submit. It never edits the response and never blocks submission — the user may accept or ignore it.
 */
export default function ReturnReplyModal({ show, documentNo, questionText = '', onClose, onSubmit }) {
  const toast = useToast();
  const [text, setText] = useState('');
  const [ai, setAi] = useState(null);       // last validation result
  const [checking, setChecking] = useState(false);
  const [chain, setChain] = useState({ loading: true, data: null });
  const [receiver, setReceiver] = useState(null);
  const [saving, setSaving] = useState(false);
  useEffect(() => {
    if (!show) return;
    setText(''); setAi(null); setSaving(false); setChain({ loading: true, data: null });
    nfaService.returnChain(documentNo).then((data) => { setChain({ loading: false, data }); setReceiver(defaultReceiver(data)); })
      .catch((e) => { toast.error(e); setChain({ loading: false, data: null }); });
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [show, documentNo]);
  const question = chain.data?.question || questionText;

  const validate = async () => {
    if (!plain(text)) { toast.warning('Please put your comments here and try again.'); return null; }
    setChecking(true);
    try { const r = await nfaService.validateClarification(documentNo, plain(question), plain(text)); setAi(r); return r; }
    catch (e) { toast.error(e); return null; }
    finally { setChecking(false); }
  };

  const submit = async () => {
    const err = reviewTextError(text, 'reply');
    if (err) { toast.warning(err); return; }
    setSaving(true);
    try { await onSubmit(text.trim(), receiver); } finally { setSaving(false); }
  };

  const ui = ai ? (STATUS_UI[ai.status] || STATUS_UI['Partially Complete']) : null;

  return (
    <Modal show={show} onClose={onClose} size="lg" icon="fa-solid fa-reply" title={`Reply & re-submit · ${documentNo}`}
      footer={<><button className="btn btn-light" onClick={onClose}>Close</button>
        <button className="btn btn-outline-primary" onClick={validate} disabled={checking}>
          <i className={`fa-solid ${checking ? 'fa-spinner fa-spin' : 'fa-robot'} me-1`} />{checking ? 'Checking…' : 'Check with AI'}</button>
        <LoadingButton loading={saving} disabled={chain.loading} icon="fa-solid fa-paper-plane" onClick={submit}>Re-submit</LoadingButton></>}>
      <p className="small text-body-secondary">This NFA was returned to you. Explain the changes made before re-submitting.</p>
      {question && (
        <div className="alert alert-light border small mb-2"><strong><i className="fa-solid fa-rotate-left me-1" />{chain.data?.returnedBy ? `${chain.data.returnedBy} asked:` : 'Clarification raised:'}</strong> {plain(question)}</div>
      )}
      <ReturnChainPicker chain={chain.data} loading={chain.loading} value={receiver} onChange={setReceiver} />
      <label className="form-label mt-3" htmlFor="reply-text">Reply <span className="text-danger">*</span></label>
      <PlainTextArea id="reply-text" value={text} onChange={(v) => { setText(v); if (ai) setAi(null); }} placeholder="Please put your comments here" minHeight={160} />

      {ai && (
        <div className={`alert alert-${ui.tone} mt-3 mb-0`}>
          <div className="d-flex align-items-center mb-1">
            <i className={`fa-solid ${ui.icon} me-2`} />
            <strong>{ai.status}</strong>
            <span className="badge bg-light text-dark ms-2">{ai.category}</span>
            {ai.llmUsed && <span className="badge bg-info-subtle text-info-emphasis ms-2" title="Refined by AI model">AI</span>}
            <span className="ms-auto small text-body-secondary">Advisory only — you can submit anyway</span>
          </div>
          {ai.explanation && <div className="small mb-1">{ai.explanation}</div>}
          {ai.missing?.length > 0 && (
            <ul className="small mb-1">{ai.missing.map((m, i) => <li key={i}>{m}</li>)}</ul>
          )}
          {ai.suggestion && <div className="small fst-italic"><i className="fa-solid fa-lightbulb me-1" />{ai.suggestion}</div>}
        </div>
      )}
    </Modal>
  );
}
