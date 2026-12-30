import { useEffect, useState } from 'react';
import EmptyState from '../common/EmptyState';
import { LoadingBlock } from '../common/Loader';
import PlainText from '../common/PlainText';
import { nfaService } from '../../services/nfaService';
import { formatDateTime } from '../../utils/formatters';

/** Event code -> label + icon for the Activity Log. */
const EVENT_META = {
  CREATED: { label: 'Created', icon: 'fa-regular fa-file' },
  SUBMITTED: { label: 'Submitted', icon: 'fa-solid fa-paper-plane' },
  APPROVED: { label: 'Approved', icon: 'fa-solid fa-check' },
  FINAL_APPROVED: { label: 'Final approved', icon: 'fa-solid fa-square-check' },
  REJECTED: { label: 'Rejected', icon: 'fa-solid fa-ban' },
  RETURNED: { label: 'Returned', icon: 'fa-solid fa-rotate-left' },
  RETURN_CLOSED: { label: 'Return closed', icon: 'fa-solid fa-lock' },
  RETURN_CREATED: { label: 'Return created', icon: 'fa-solid fa-rotate-left' },
  RESUBMITTED: { label: 'Resubmitted', icon: 'fa-solid fa-arrow-rotate-right' },
  PEER_REMARK: { label: 'Peer remark', icon: 'fa-solid fa-comment-dots' },
  REMINDER: { label: 'Reminder sent', icon: 'fa-solid fa-envelope' },
  APPROVER_SWITCHED: { label: 'Approver changed', icon: 'fa-solid fa-right-left' },
  APPROVER_PLANNED: { label: 'Later approver changed', icon: 'fa-solid fa-right-left' },
};
const meta = (e) => EVENT_META[e] || { label: e, icon: 'fa-solid fa-circle-info' };
const isSystem = (e) => e === 'RETURN_CLOSED';

/**
 * Activity Log / Workflow History tab. Loads the audit trail + return history for ONE document.
 * Latest event first. Shows loading / empty / error states and distinguishes Active vs Closed returns.
 * Pass `preloaded` ({ events, returns }) to reuse a fetch the parent already made.
 */
export default function ActivityLogTab({ documentNo, preloaded }) {
  const [state, setState] = useState({ loading: !preloaded, error: null, data: preloaded || null });

  useEffect(() => {
    if (preloaded) { setState({ loading: false, error: null, data: preloaded }); return; }
    if (!documentNo) { setState({ loading: false, error: null, data: { events: [], returns: [] } }); return; }
    let alive = true;
    setState((s) => ({ ...s, loading: true, error: null }));
    nfaService.activity(documentNo)
      .then((res) => { if (alive) setState({ loading: false, error: null, data: res.data || res }); })
      .catch((e) => { if (alive) setState({ loading: false, error: typeof e === 'string' ? e : 'Could not load the activity log.', data: null }); });
    return () => { alive = false; };
  }, [documentNo, preloaded]);

  if (state.loading) return <LoadingBlock />;
  if (state.error) return <EmptyState title="Could not load activity" icon="fa-solid fa-triangle-exclamation" message={state.error} />;

  const events = state.data?.events || [];
  const returns = state.data?.returns || [];
  if (!events.length && !returns.length)
    return <EmptyState title="No activity yet" icon="fa-regular fa-rectangle-list" message="Workflow events will appear here as the document moves through approval." />;

  return (
    <div className="nfa-activity">
      {returns.length > 0 && (
        <div className="mb-4">
          <h6 className="text-body-secondary mb-2"><i className="fa-solid fa-rotate-left me-2" />Return history</h6>
          <div className="d-flex flex-column gap-2">
            {returns.map((r) => (
              <div key={r.code} className={`card border-start border-3 ${r.status === 'ACTIVE' ? 'border-warning' : 'border-secondary'}`}>
                <div className="card-body py-2 px-3">
                  <div className="d-flex justify-content-between align-items-center mb-1">
                    <span className="small"><strong>{r.returnedBy || '—'}</strong> <i className="fa-solid fa-arrow-right-long mx-1 text-body-secondary" /> <strong>{r.returnedTo || '—'}</strong></span>
                    <span className={`badge rounded-pill ${r.status === 'ACTIVE' ? 'text-bg-warning' : 'text-bg-secondary'}`}>{r.status === 'ACTIVE' ? 'Active' : 'Closed'}</span>
                  </div>
                  {r.remark ? <div className="small mb-1"><PlainText text={r.remark} /></div> : null}
                  <div className="small text-body-secondary">Raised {formatDateTime(r.createdOn)}{r.closedOn ? ` · Closed ${formatDateTime(r.closedOn)}` : ''}</div>
                  {r.closureMessage ? <div className="small fst-italic text-body-secondary mt-1"><i className="fa-solid fa-circle-info me-1" />{r.closureMessage}</div> : null}
                </div>
              </div>
            ))}
          </div>
        </div>
      )}

      <h6 className="text-body-secondary mb-2"><i className="fa-solid fa-clock-rotate-left me-2" />Workflow events</h6>
      <div className="table-responsive">
        <table className="table table-sm nfa-activity-table align-middle">
          <thead>
            <tr>
              <th style={{ whiteSpace: 'nowrap' }}>Date &amp; Time</th>
              <th>Action</th>
              <th>Performed By</th>
              <th>From</th>
              <th>To</th>
              <th>Status</th>
              <th>Remarks</th>
            </tr>
          </thead>
          <tbody>
            {events.map((e) => {
              const m = meta(e.event);
              return (
                <tr key={e.code} className={isSystem(e.event) ? 'table-light' : undefined}>
                  <td style={{ whiteSpace: 'nowrap' }}>{formatDateTime(e.date)}</td>
                  <td><i className={`${m.icon} me-2 text-body-secondary`} />{m.label}</td>
                  <td>{e.performedBy || '—'}</td>
                  <td>{e.fromName || '—'}</td>
                  <td>{e.toName || '—'}</td>
                  <td className="small">{e.prevStatus ? `${e.prevStatus} → ` : ''}{e.newStatus || '—'}</td>
                  <td className="small">{e.remarks ? <PlainText text={e.remarks} /> : <span className="text-body-secondary">—</span>}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );
}
