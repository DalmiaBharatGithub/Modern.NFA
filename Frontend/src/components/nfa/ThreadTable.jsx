import EmptyState from '../common/EmptyState';
import { LoadingBlock } from '../common/Loader';
import PlainText from '../common/PlainText';
import { formatDateTime } from '../../utils/formatters';

/** Clarification (gvClarification) and Collaboration (gvPeerreview) conversation view. */
export default function ThreadTable({ rows = [], loading, emptyTitle, emptyIcon }) {
  if (loading) return <LoadingBlock />;
  if (!rows.length) return <EmptyState title={emptyTitle} icon={emptyIcon} message="Messages will appear here once raised." />;
  return (
    <div className="nfa-thread">
      {rows.map((r, i) => (
        <div className="nfa-thread-item" key={i}>
          <div className="nfa-bubble nfa-bubble-in">
            <div className="nfa-bubble-meta"><i className="fa-solid fa-circle-question me-1" /><strong>{r.initiatedBy}</strong> · {formatDateTime(r.initiatedOn)}</div>
            <PlainText text={r.comment} />
          </div>
          {r.reply ? (
            <div className="nfa-bubble nfa-bubble-out">
              <div className="nfa-bubble-meta"><i className="fa-solid fa-reply me-1" /><strong>{r.repliedBy}</strong> · {formatDateTime(r.repliedOn)}</div>
              <PlainText text={r.reply} />
            </div>
          ) : <div className="small text-body-secondary ms-4"><i className="fa-regular fa-clock me-1" />Awaiting reply</div>}
        </div>
      ))}
    </div>
  );
}
