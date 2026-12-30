import EmptyState from '../common/EmptyState';
import PlainText from '../common/PlainText';
import { LoadingBlock } from '../common/Loader';
import { formatDateTime } from '../../utils/formatters';

/** Approvers the document can be sent back to; the one who started the return chain is preselected. */
export const defaultReceiver = (chain) => chain?.steps?.find((s) => s.isDefault)?.approverId ?? null;

/**
 * Return chain with the choice of the receiver (reply & re-submit, re-approve).
 * chain = { returnedBy, question, steps }; value = approverId.
 */
export default function ReturnChainPicker({ chain, loading, value, onChange }) {
  if (loading) return <LoadingBlock rows={2} />;
  if (!chain?.steps?.length) return <EmptyState icon="fa-solid fa-route" title="No open return" message="The document goes to the next approver." />;
  const at = chain.steps.findIndex((s) => s.approverId === value);
  const skipped = at < 0 ? [] : chain.steps.slice(at + 1).map((s) => s.name);
  return (
    <fieldset className="nfa-chain">
      <legend className="form-label mb-1">Return chain – send the document to</legend>
      {chain.steps.map((s, i) => (
        <label key={s.approverId} className={`nfa-chain-step ${s.approverId === value ? 'active' : ''}`}>
          <input type="radio" className="form-check-input" name="return-receiver" checked={s.approverId === value} onChange={() => onChange(s.approverId)} />
          <span className="nfa-chain-body">
            <span><strong>{i + 1}. {s.name}</strong> <span className="text-body-secondary">(level {s.level}) returned it to {s.returnedTo || '-'} · {formatDateTime(s.date)}</span>
              {s.isDefault && <span className="badge text-bg-primary ms-2">Started the return</span>}</span>
            <PlainText text={s.remark} className="small" />
          </span>
        </label>
      ))}
      <div className="form-text">
        {skipped.length > 0 ? `Bypassed: ${skipped.join(', ')}. ` : ''}
        {at > 0 ? `${chain.steps[at].name} answers next; the document then goes on to ${chain.steps[0].name}.` : ''}
      </div>
    </fieldset>
  );
}
