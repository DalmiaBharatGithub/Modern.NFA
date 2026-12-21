import { useMemo, useState } from 'react';
import StatusBadge from '../common/StatusBadge';
import EmptyState from '../common/EmptyState';
import { LoadingBlock } from '../common/Loader';
import { DOC_STATUS, effectiveStatus } from '../../utils/constants';
import { formatDate, formatLacs } from '../../utils/formatters';

/**
 * "My NFA" side panel (legacy openNav()/docGrid). Action rules from docGrid_RowDataBound:
 *  status 0 (draft/returned): View, Edit, Delete | 5 (bin): View, Delete | 2 / 9: View only.
 */
export default function MyNfaDrawer({ show, onClose, documents = [], loading, onView, onEdit, onDelete, canModify = true, canDelete = true }) {
  const [q, setQ] = useState('');
  const [statusFilter, setStatusFilter] = useState(null); // null = all statuses
  const list = useMemo(() => documents.filter((d) => {
    const matchesText = `${d.documentNo} ${d.title} ${d.docTypeName}`.toLowerCase().includes(q.toLowerCase());
    const matchesStatus = statusFilter === null || effectiveStatus(d.status, d.returnStatus) === statusFilter;
    return matchesText && matchesStatus;
  }), [documents, q, statusFilter]);
  const FILTERS = [DOC_STATUS.DRAFT, DOC_STATUS.RETURNED, DOC_STATUS.UNDER_APPROVAL, DOC_STATUS.APPROVED, DOC_STATUS.REJECTED];

  return (
    <>
      <div className={`offcanvas offcanvas-end nfa-drawer ${show ? 'show' : ''}`} tabIndex={-1} aria-labelledby="myNfaTitle" style={{ visibility: show ? 'visible' : 'hidden' }}>
        <div className="offcanvas-header border-bottom">
          <h5 className="offcanvas-title" id="myNfaTitle"><i className="fa-solid fa-server me-2 text-primary" />My NFAs</h5>
          <button type="button" className="btn-close" aria-label="Close" onClick={onClose} />
        </div>
        <div className="p-3 border-bottom">
          <div className="input-group input-group-sm">
            <span className="input-group-text bg-white"><i className="fa-solid fa-magnifying-glass" /></span>
            <input className="form-control" placeholder="Search NFA" value={q} onChange={(e) => setQ(e.target.value)} />
          </div>
          <div className="d-flex flex-wrap gap-2 mt-2 small text-body-secondary align-items-center">
            <button type="button" className={`btn btn-sm py-0 px-2 ${statusFilter === null ? 'btn-primary' : 'btn-outline-secondary'}`} onClick={() => setStatusFilter(null)}>All</button>
            {FILTERS.map((s) => (
              <button type="button" key={s} className="btn btn-sm p-0 border-0 bg-transparent" style={{ opacity: statusFilter === s ? 1 : 0.55, outline: statusFilter === s ? '2px solid var(--bs-primary, #0d6efd)' : 'none', outlineOffset: 2, borderRadius: 4 }}
                onClick={() => setStatusFilter((cur) => (cur === s ? null : s))} title="Filter by this status">
                <StatusBadge status={s} />
              </button>
            ))}
          </div>
        </div>
        <div className="offcanvas-body p-0">
          {loading ? <div className="p-3"><LoadingBlock /></div> : list.length === 0 ? <EmptyState title="No NFAs" message="Documents you create will appear here." /> : (
            <ul className="list-group list-group-flush">
              {list.map((d) => {
                const st = effectiveStatus(d.status, d.returnStatus);
                // Drafts are editable; a document returned to the creator is editable so it can be revised and resubmitted.
                const editable = Number(d.status) === DOC_STATUS.DRAFT || st === DOC_STATUS.RETURNED;
                const deletable = editable || Number(d.status) === DOC_STATUS.REJECTED;
                return (
                  <li key={d.documentNo} className="list-group-item nfa-drawer-item">
                    <div className="d-flex justify-content-between align-items-start gap-2">
                      <div className="min-w-0">
                        <div className="fw-semibold small text-primary text-truncate">{d.documentNo}</div>
                        <div className="text-truncate-2 small">{d.title}</div>
                        <div className="small text-body-secondary">{d.docTypeName} · ₹ {formatLacs(d.cost)} L · {formatDate(d.createdOn)}</div>
                      </div>
                      <StatusBadge status={st} />
                    </div>
                    <div className="btn-group btn-group-sm mt-2" role="group">
                      <button type="button" className="btn btn-outline-info" title="View" onClick={() => onView(d)}><i className="fa-regular fa-eye" /> View</button>
                      <button type="button" className="btn btn-outline-success" title="Change" disabled={!editable || !canModify} onClick={() => onEdit(d)}><i className="fa-regular fa-pen-to-square" /> Edit</button>
                      <button type="button" className="btn btn-outline-danger" title="Delete" disabled={!deletable || !canDelete} onClick={() => onDelete(d)}><i className="fa-regular fa-trash-can" /> Delete</button>
                    </div>
                  </li>
                );
              })}
            </ul>
          )}
        </div>
      </div>
      {show && <div className="offcanvas-backdrop fade show" onClick={onClose} />}
    </>
  );
}
