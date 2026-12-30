import EmptyState from '../common/EmptyState';
import PlainText from '../common/PlainText';
import { LoadingBlock } from '../common/Loader';
import { formatDateTime } from '../../utils/formatters';

const STEP = {
  RETURN: { icon: 'fa-solid fa-rotate-left', tone: 'warning', verb: 'returned the document to' },
  REPLY: { icon: 'fa-solid fa-reply', tone: 'info', verb: 're-approved and sent the document to' },
  RESUBMIT: { icon: 'fa-solid fa-paper-plane', tone: 'success', verb: 'resubmitted the document to' },
};

/** Remark of the return that is still waiting for an answer ('' when there is none). */
export const openReturnRemark = (log = []) => { const last = log[log.length - 1]; return last?.action === 'RETURN' ? last.remark : ''; };

/**
 * Clarification history from the Return Log: one block per return cycle, newest first, with every step in the order it happened.
 * A resubmission is summarised on top: who resubmitted, the initial return approver (who receives the document) and who was skipped.
 */
export default function ClarificationTab({ rows = [], loading, compact = false }) {
  if (loading) return <LoadingBlock />;
  if (!rows.length) return <EmptyState title="No clarifications" icon="fa-regular fa-circle-question" message="Returns and resubmissions of this document will appear here." />;
  const cycles = [...new Set(rows.map((r) => r.cycle))].sort((a, b) => (compact ? a - b : b - a));
  return (
    <div className="nfa-returnlog">
      {cycles.map((c) => {
        const steps = rows.filter((r) => r.cycle === c);
        const last = steps[steps.length - 1];
        const answer = [...steps].reverse().find((r) => r.action !== 'RETURN');
        // Sent back to an approver in the middle of the chain: that approver still has to answer the initial return approver.
        const waiting = last.action === 'RETURN' || (last.to && last.initialApprover && last.to !== last.initialApprover) ? last : null;
        return (
          <section className="nfa-subcard mb-3" key={c}>
            <h6 className="d-flex align-items-center gap-2 mb-2">Return {c}
              {waiting ? <span className="badge text-bg-warning">Waiting for {waiting.to || 'reply'}</span> : <span className="badge text-bg-success">Answered</span>}
            </h6>
            {answer && (
              <div className="row g-2 mb-3">
                <div className="col-12 col-md-4"><div className="nfa-kv"><span>{answer.action === 'REPLY' ? 'Re-approved by' : 'Resubmitted by'}</span><strong>{answer.by}</strong></div></div>
                <div className="col-12 col-md-4"><div className="nfa-kv"><span>Initial return approver</span><strong>{answer.initialApprover || '-'}</strong></div></div>
                <div className="col-12 col-md-4"><div className="nfa-kv"><span>Skipped approvers</span><strong>{answer.skipped || 'None'}</strong></div></div>
                <div className="col-12"><div className="nfa-kv"><span>{answer.action === 'REPLY' ? 'Reply' : 'Resubmission remark'}</span><PlainText text={answer.remark || '-'} /></div></div>
              </div>
            )}
            <ol className="nfa-returnlog-steps">
              {steps.map((r) => {
                const s = STEP[r.action] || STEP.RETURN;
                return (
                  <li key={r.id}>
                    <i className={`${s.icon} text-${s.tone}`} aria-hidden="true" />
                    <div>
                      <div><strong>{r.by}</strong>{r.byLevel > 0 ? <span className="text-body-secondary"> (level {r.byLevel})</span> : null} {s.verb} <strong>{r.to || 'the next step'}</strong>
                        <span className="text-body-secondary small ms-2">{formatDateTime(r.date)}</span></div>
                      {r.remark && <PlainText text={r.remark} className="small" />}
                      {r.skipped && <div className="small text-body-secondary">Skipped: {r.skipped}</div>}
                    </div>
                  </li>
                );
              })}
            </ol>
          </section>
        );
      })}
    </div>
  );
}
