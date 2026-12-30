import { useEffect, useMemo, useRef, useState } from 'react';
import Modal from '../../../components/common/Modal';
import TabNav from '../../../components/common/TabNav';
import { LoadingBlock } from '../../../components/common/Loader';
import { useToast } from '../../../context/ToastContext';
import { routingService } from '../../../services/routingService';
import { formatDateTime, formatLacs } from '../../../utils/formatters';

const HEADER = [
  ['business', 'Business'], ['ou', 'Operating Unit'], ['prGroup', 'Department'], ['docTypeName', 'Document Type'], ['line', 'Line'], ['budgetName', 'Budgeted / Unbudgeted'],
];
const ACTION_LABEL = { INSERT: 'Created', UPDATE: 'Changed (previous values)', DELETE: 'Removed' };

/** Level-by-level comparison of a log entry (historical) with the present configuration. */
export function compareLevels(present, historical) {
  const levels = [...new Set([...present.map((r) => r.level), ...historical.map((r) => r.level)])].sort((a, b) => a - b);
  return levels.map((level) => {
    const p = present.find((r) => r.level === level);
    const h = historical.find((r) => r.level === level);
    if (p && !h) return { level, kind: 'added', p, h };
    if (!p && h) return { level, kind: 'removed', p, h };
    const changed = Number(p.approverId) !== Number(h.approverId) || Number(p.amount) !== Number(h.amount);
    return { level, kind: changed ? 'modified' : 'same', p, h };
  });
}

const KIND = {
  added: { cls: 'table-success', badge: 'text-bg-success', text: 'Added (only in present)' },
  removed: { cls: 'table-danger', badge: 'text-bg-danger', text: 'Removed (only in log)' },
  modified: { cls: 'table-warning', badge: 'text-bg-warning', text: 'Modified' },
  same: { cls: '', badge: 'text-bg-light border', text: 'Unchanged' },
};

const Levels = ({ rows }) => (
  <div className="table-responsive">
    <table className="table nfa-table align-middle mb-0">
      <thead><tr><th>Level</th><th>Approver</th><th className="text-end">DoA Limit (Lacs)</th></tr></thead>
      <tbody>{rows.map((r) => (
        <tr key={`${r.level}-${r.approverId}`}><td><span className="nfa-level">L-{String(r.level).padStart(2, '0')}</span></td>
          <td className="fw-semibold">{r.approver}</td><td className="text-end">{formatLacs(r.amount)}</td></tr>
      ))}</tbody>
    </table>
  </div>
);

/** Routing Logs (Module 7): Present (NFA_ROUTING) and Logs (NFA_ROUTING_LOGS) with a Present-vs-Log comparison. Read-only. */
export default function RoutingLogsModal({ routingId, onClose }) {
  const toast = useToast();
  const [state, setState] = useState({ loading: true, data: null });
  const [tab, setTab] = useState('present');
  const [selected, setSelected] = useState(null);

  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  useEffect(() => {
    if (!routingId) return;
    setState({ loading: true, data: null }); setTab('present'); setSelected(null);
    routingService.history(routingId)
      .then((data) => { setState({ loading: false, data }); setSelected(data.logs?.[0]?.key || null); })
      .catch((e) => { toast.error(e); closeRef.current(); });
  }, [routingId, toast]);

  const data = state.data;
  const entry = data?.logs?.find((l) => l.key === selected);
  const diff = useMemo(() => (entry ? compareLevels(data.present, entry.rows) : []), [entry, data]);
  const head = (rows) => rows?.[0] || {};

  return (
    <Modal show={!!routingId} onClose={onClose} size="xl" icon="fa-solid fa-clock-rotate-left" title={`Routing Logs · Routing ID ${routingId || ''}`}
      footer={<button className="btn btn-light" onClick={onClose}>Close</button>}>
      {state.loading ? <LoadingBlock rows={6} /> : (
        <>
          <TabNav active={tab} onChange={setTab} tabs={[
            { key: 'present', label: 'Present', icon: 'fa-solid fa-circle-check' },
            { key: 'logs', label: 'Logs', icon: 'fa-solid fa-clock-rotate-left', badge: data.logs.length || null },
          ]} />
          {data.note && <div className="alert alert-info small py-2 mt-3 mb-0"><i className="fa-solid fa-circle-info me-1" />{data.note}</div>}

          {tab === 'present' && (
            <div className="mt-3">
              <div className="alert alert-success small py-2"><i className="fa-solid fa-circle-check me-1" />Current configuration (NFA_ROUTING, active rows).</div>
              {data.present.length === 0 ? <p className="text-body-secondary">This release strategy is not active.</p> : (
                <>
                  <div className="row g-2 mb-3">
                    {HEADER.map(([k, label]) => (
                      <div className="col-6 col-lg-4" key={k}><div className="nfa-kv"><span>{label}</span><strong>{head(data.present)[k] || '-'}</strong></div></div>
                    ))}
                  </div>
                  <Levels rows={data.present} />
                </>
              )}
            </div>
          )}

          {tab === 'logs' && (
            data.logs.length === 0 ? <p className="text-body-secondary mt-3">No log entries for this routing ID.</p> : (
              <div className="row g-3 mt-1">
                <div className="col-12 col-lg-4">
                  <div className="list-group" style={{ maxHeight: 460, overflowY: 'auto' }}>
                    {data.logs.map((l) => (
                      <button type="button" key={l.key} onClick={() => setSelected(l.key)}
                        className={`list-group-item list-group-item-action ${selected === l.key ? 'nfa-log-selected' : ''}`} aria-current={selected === l.key}>
                        <div className="fw-semibold">{l.when ? formatDateTime(l.when) : 'Date not recorded'}</div>
                        <div className="small">{ACTION_LABEL[l.action] || l.action || 'Change'} · {l.rows.length} level(s)</div>
                        {l.user && <div className="small opacity-75">by {l.user}</div>}
                      </button>
                    ))}
                  </div>
                </div>
                <div className="col-12 col-lg-8">
                  {entry && (
                    <>
                      <div className="small text-body-secondary mb-2">
                        Comparing the selected log entry (<strong>historical</strong>) with the <strong>present</strong> configuration.
                      </div>
                      <div className="table-responsive mb-3">
                        <table className="table table-sm nfa-table align-middle mb-0">
                          <thead><tr><th>Field</th><th>Historical</th><th>Present</th></tr></thead>
                          <tbody>{HEADER.map(([k, label]) => {
                            const hv = head(entry.rows)[k] || '-';
                            const pv = head(data.present)[k] || '-';
                            return (
                              <tr key={k} className={hv !== pv ? 'table-warning' : ''}>
                                <td>{label}</td><td>{hv}</td><td className={hv !== pv ? 'fw-semibold' : ''}>{pv}</td>
                              </tr>
                            );
                          })}</tbody>
                        </table>
                      </div>
                      <div className="table-responsive">
                        <table className="table nfa-table align-middle mb-0">
                          <thead><tr><th>Level</th><th>Historical approver</th><th>Present approver</th><th className="text-end">Historical DoA</th><th className="text-end">Present DoA</th><th>Change</th></tr></thead>
                          <tbody>{diff.map((d) => (
                            <tr key={d.level} className={KIND[d.kind].cls}>
                              <td><span className="nfa-level">L-{String(d.level).padStart(2, '0')}</span></td>
                              <td>{d.h ? d.h.approver : '-'}</td>
                              <td className={d.kind === 'modified' && d.p && d.h && d.p.approverId !== d.h.approverId ? 'fw-semibold' : ''}>{d.p ? d.p.approver : '-'}</td>
                              <td className="text-end">{d.h ? formatLacs(d.h.amount) : '-'}</td>
                              <td className={`text-end ${d.kind === 'modified' && d.p && d.h && Number(d.p.amount) !== Number(d.h.amount) ? 'fw-semibold' : ''}`}>{d.p ? formatLacs(d.p.amount) : '-'}</td>
                              <td><span className={`badge ${KIND[d.kind].badge}`}>{KIND[d.kind].text}</span></td>
                            </tr>
                          ))}</tbody>
                        </table>
                      </div>
                      <div className="d-flex flex-wrap gap-3 small mt-2">
                        <span><span className="badge text-bg-success">&nbsp;</span> added</span>
                        <span><span className="badge text-bg-warning">&nbsp;</span> modified</span>
                        <span><span className="badge text-bg-danger">&nbsp;</span> removed</span>
                      </div>
                    </>
                  )}
                </div>
              </div>
            )
          )}
        </>
      )}
    </Modal>
  );
}
