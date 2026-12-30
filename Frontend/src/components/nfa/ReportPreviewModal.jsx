import { useEffect, useState } from 'react';
import Modal from '../common/Modal';
import SafeHtml from '../common/SafeHtml';
import PlainText from '../common/PlainText';
import ClarificationTab from './ClarificationTab';
import { LoadingBlock } from '../common/Loader';
import { nfaService } from '../../services/nfaService';
import { attachmentService } from '../../services/attachmentService';
import { useToast } from '../../context/ToastContext';
import { formatDate } from '../../utils/formatters';
import { GAIN_TYPES, TERMS } from '../../utils/constants';

const LETTERHEAD = `${import.meta.env.BASE_URL}assets/images/brand/proposal-header.png`;
const codeLabel = (list, v) => list.find((o) => String(o.value) === String(v))?.label || (v ?? '');

/** Map an approval status text to an icon (same iconography as the Approvals tab). Text kept as tooltip. */
/**function statusIcon(status) {
  const s = (status || '').toLowerCase();
  if (!s) return { icon: 'fa-regular fa-clock', tone: 'secondary', label: 'Waiting' };
  if (s.includes('reject')) return { icon: 'fa-solid fa-circle-xmark', tone: 'danger', label: status };
  if (s.includes('return')) return { icon: 'fa-solid fa-rotate-left', tone: 'warning', label: status };
  if (s.includes('forward') || s.includes('await') || s.includes('pending') || s.includes('under approval'))
    return { icon: 'fa-solid fa-hourglass-half', tone: 'warning', label: status };
  if (s.includes('approv')) return { icon: 'fa-solid fa-circle-check', tone: 'success', label: status };
  if (s.includes('draft')) return { icon: 'fa-regular fa-file', tone: 'secondary', label: status };
  return { icon: 'fa-regular fa-clock', tone: 'secondary', label: status };
}**/
/** Map an approval status text to an icon (same iconography as the Approvals tab). Text kept as tooltip. */
function statusIcon(status) {
  const s = (status || '').toLowerCase();
  if (!s) return { icon: 'fa-regular fa-clock', tone: 'secondary', label: 'Waiting' };
  if (s.includes('reject')) return { icon: 'fa-solid fa-circle-xmark', tone: 'danger', label: 'Returned' };
  if (s.includes('return')) return { icon: 'fa-solid fa-rotate-left', tone: 'warning', label: 'Rejected' };
  if (s.includes('await') || s.includes('pending') || s.includes('under approval')) return { icon: 'fa-solid fa-hourglass-half', tone: 'warning', label: 'Awaiting approval' };
  if (s.includes('forward') || s.includes('approv')) return { icon: 'fa-solid fa-circle-check', tone: 'success', label: 'Approved from this level' };
  return { icon: 'fa-regular fa-clock', tone: 'secondary', label: status };
}


/** Bordered section wrapper for the print preview. */
function Section({ title, icon, children, when = true }) {
  if (!when) return null;
  return (
    <section className="nfa-print-section">
      <h6 className="nfa-print-section-head"><i className={`${icon} me-2`} />{title}</h6>
      <div className="nfa-print-section-body">{children}</div>
    </section>
  );
}

/**
 * NFA Print Preview (Requirement 1) — a complete, professional, A4-ready rendering of the saved proposal:
 * header details, full description, cost & budget, gain / payback / ROI, clarifications & responses,
 * collaboration / reviewer comments, approval details & history, and attachments. Used by both the
 * document-creation and document-review screens. Navigation and controls are hidden while printing.
 */
export default function ReportPreviewModal({ documentNo, onClose }) {
  const toast = useToast();
  const [data, setData] = useState(null);
  const [files, setFiles] = useState([]);
  const [approvals, setApprovals] = useState([]);
  const [returnLog, setReturnLog] = useState([]);
  const [collaborations, setCollaborations] = useState([]);

  useEffect(() => {
    if (!documentNo) return;
    setData(null); setFiles([]); setApprovals([]); setReturnLog([]); setCollaborations([]);
    // The report is essential; the workflow sections are best-effort so a missing one never blocks the preview.
    nfaService.report(documentNo).then(setData).catch((e) => toast.error(e));
    attachmentService.list(documentNo).then(setFiles).catch(() => {});
    nfaService.approvals(documentNo).then(setApprovals).catch(() => {});
    nfaService.returnLog(documentNo).then(setReturnLog).catch(() => {});
    nfaService.collaborations(documentNo).then(setCollaborations).catch(() => {});
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [documentNo]);

  const F = data?.fields || {};
  const v = (k) => (F[k] ?? '').toString().trim();
  // Gain payback rows (Gain only — the Loss card is intentionally hidden). Show a row only when it has a value.
  const gpRows = [
    ['Value (Lacs ₹ / Year)', v('mfgTotal_Gain')],
    ['Type', codeLabel(GAIN_TYPES, v('mfgExpencetype_Gain'))],
    ['Term', codeLabel(TERMS, v('mfgTerm_Gain'))],
    ['Clinker (Rs./MT)', v('mfgClinker_Gain')],
    ['Cement (Rs./MT)', v('mfgCement_Gain')],
    ['ROI (Month)', v('mfgCapexROI_Gain')],
  ].filter(([, g]) => g);
  const attachNote = v('mfgAttachment_Desc');

  const threads = (list) => list.map((t, i) => (
    <div className="nfa-print-thread" key={i}>
      <div className="nfa-print-thread-q"><strong>{t.initiatedBy || '—'}</strong>{t.initiatedOn ? <span className="text-body-secondary small ms-2">{formatDate(t.initiatedOn)}</span> : null}<PlainText text={t.comment || '—'} /></div>
      {(t.reply || t.repliedBy) && (
        <div className="nfa-print-thread-a"><strong>↳ {t.repliedBy || '—'}</strong>{t.repliedOn ? <span className="text-body-secondary small ms-2">{formatDate(t.repliedOn)}</span> : null}<PlainText text={t.reply || '—'} /></div>
      )}
    </div>
  ));

  return (
    <Modal show={!!documentNo} onClose={onClose} size="xl" icon="fa-solid fa-print" title={`Print Preview — ${documentNo}`}
      footer={<><button className="btn btn-light" onClick={onClose}>Close</button><button className="btn btn-primary" onClick={() => window.print()}><i className="fa-solid fa-print me-1" />Print</button></>}>
      {!data ? <LoadingBlock /> : (
        <div className="nfa-print-area">
          <img src={LETTERHEAD} alt="Dalmia Bharat" className="nfa-print-banner" />
          <div className="nfa-print-doc-title">Note For Approval</div>
          <h5 className="mb-3">{data.title}</h5>

          <Section title="Proposal Details" icon="fa-solid fa-circle-info">
            <div className="row g-2">
              {data.sections?.map(([k, val]) => (
                <div className="col-6 col-md-4" key={k}><div className="nfa-kv"><span>{k}</span><strong>{val || '-'}</strong></div></div>
              ))}
            </div>
          </Section>

          <Section title="Description &amp; Justification" icon="fa-solid fa-align-left" when={!!data.body}>
            <SafeHtml html={data.body} className="nfa-report-body-inner" />
          </Section>

          <Section title="Gain, Payback &amp; ROI" icon="fa-solid fa-scale-balanced" when={gpRows.length > 0}>
            <table className="nfa-print-table">
              <thead><tr><th>Metric</th><th>Gain</th></tr></thead>
              <tbody>{gpRows.map(([m, g]) => <tr key={m}><td>{m}</td><td>{g}</td></tr>)}</tbody>
            </table>
          </Section>

          <Section title="Clarifications &amp; Responses" icon="fa-solid fa-comments" when={returnLog.length > 0}>
            <ClarificationTab rows={returnLog} compact />
          </Section>

          <Section title="Collaboration / Reviewer Comments" icon="fa-solid fa-users" when={collaborations.length > 0}>
            {threads(collaborations)}
          </Section>

          <Section title="Approval Details &amp; History" icon="fa-solid fa-list-check" when={approvals.length > 0}>
            <table className="nfa-print-table">
              <thead><tr><th>Level</th><th>Approver</th><th>Status</th><th>Received</th><th>Action Date</th><th>Remarks</th></tr></thead>
              <tbody>
                {approvals.map((a) => (
                  <tr key={a.id || `${a.level}-${a.code}`}>
                    <td className="text-center">{a.level}</td>
                    <td>{[a.code, a.approver].filter(Boolean).join(' — ')}</td>
                    <td className="text-center">{(() => { const s = statusIcon(a.status); return <i className={`${s.icon} text-${s.tone}`} title={s.label} aria-label={s.label} />; })()}</td>
                    <td>{a.receivedOn ? formatDate(a.receivedOn) : '—'}</td>
                    <td>{a.actionOn ? formatDate(a.actionOn) : '—'}</td>
                    <td><PlainText text={a.comments || '—'} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </Section>

          <Section title="Attachments" icon="fa-solid fa-paperclip" when={files.length > 0 || !!attachNote}>
            {attachNote && <p className="mb-2">{attachNote}</p>}
            {files.length > 0 && (
              <ul className="list-group">
                {files.map((f) => (
                  <li key={f.id} className="list-group-item">
                    <span>{f.serial}. {f.description} <span className="text-body-secondary small">({f.fileName}, {formatDate(f.createdOn)})</span></span>
                  </li>
                ))}
              </ul>
            )}
          </Section>
        </div>
      )}
    </Modal>
  );
}
