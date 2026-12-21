import { useState, useEffect } from 'react';
import Modal from '../common/Modal';
import RichTextEditor from '../common/RichTextEditor';
import { useToast } from '../../context/ToastContext';
import { nfaService } from '../../services/nfaService';

const STATUS_UI = {
  'Complete': { tone: 'success', icon: 'fa-circle-check' },
  'Partially Complete': { tone: 'warning', icon: 'fa-circle-half-stroke' },
  'Incomplete': { tone: 'danger', icon: 'fa-circle-exclamation' },
};
const plain = (html) => (html || '').replace(/<[^>]*>/g, ' ').replace(/&nbsp;/g, ' ').trim();

/**
 * Reply to approver when re-submitting a returned NFA (reply_DIVCP / Return_Process_Approval).
 * Requirement 4: an advisory AI/heuristic check of the response against the clarification is offered before
 * submit. It never edits the response and never blocks submission — the user may accept or ignore it.
 */
export default function ReturnReplyModal({ show, documentNo, questionText = '', onClose, onSubmit }) {
  const toast = useToast();
  const [text, setText] = useState('');
  const [ai, setAi] = useState(null);       // last validation result
  const [checking, setChecking] = useState(false);
  useEffect(() => { if (show) { setText(''); setAi(null); } }, [show]);

  const validate = async () => {
    if (!plain(text)) { toast.warning('Please put your comments here and try again.'); return null; }
    setChecking(true);
    try { const r = await nfaService.validateClarification(documentNo, plain(questionText), plain(text)); setAi(r); return r; }
    catch (e) { toast.error(e); return null; }
    finally { setChecking(false); }
  };

  const submit = () => {
    if (!plain(text)) { toast.warning('Please put your comments here and try again.'); return; }
    onSubmit(text);
  };

  const ui = ai ? (STATUS_UI[ai.status] || STATUS_UI['Partially Complete']) : null;

  return (
    <Modal show={show} onClose={onClose} size="lg" icon="fa-solid fa-reply" title={`Reply & re-submit · ${documentNo}`}
      footer={<><button className="btn btn-light" onClick={onClose}>Close</button>
        <button className="btn btn-outline-primary" onClick={validate} disabled={checking}>
          <i className={`fa-solid ${checking ? 'fa-spinner fa-spin' : 'fa-robot'} me-1`} />{checking ? 'Checking…' : 'Check with AI'}</button>
        <button className="btn btn-primary" onClick={submit}><i className="fa-solid fa-paper-plane me-1" />Re-submit</button></>}>
      <p className="small text-body-secondary">This NFA was returned to you. Explain the changes made before re-submitting.</p>
      {questionText && (
        <div className="alert alert-light border small mb-2"><strong><i className="fa-solid fa-rotate-left me-1" />Clarification raised:</strong> {plain(questionText)}</div>
      )}
      <RichTextEditor value={text} onChange={(v) => { setText(v); if (ai) setAi(null); }} placeholder="Please put your comments here" minHeight={160} />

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
