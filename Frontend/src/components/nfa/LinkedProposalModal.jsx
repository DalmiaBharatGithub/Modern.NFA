import { useEffect, useMemo, useState } from 'react';
import Modal from '../common/Modal';
import { LoadingBlock } from '../common/Loader';
import EmptyState from '../common/EmptyState';
import { lookupService } from '../../services/lookupService';
import { useToast } from '../../context/ToastContext';

/**
 * Linked Proposal picker: approved NFAs (document no. + proposal text) for the user's operating unit in the
 * current and previous financial year. The user may pick one here, or type free text / leave the field blank
 * on the form — this modal only supplies a value when a row is chosen.
 */
export default function LinkedProposalModal({ show, ou, onClose, onPick }) {
  const toast = useToast();
  const [rows, setRows] = useState(null);
  const [q, setQ] = useState('');

  useEffect(() => {
    if (!show) return;
    setRows(null); setQ('');
    lookupService.approvedProposals(ou).then(setRows).catch((e) => { toast.error(e); setRows([]); });
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [show, ou]);

  const list = useMemo(() => (rows || []).filter((r) =>
    `${r.documentNo} ${r.proposalText} ${r.year}`.toLowerCase().includes(q.toLowerCase())), [rows, q]);

  return (
    <Modal show={show} onClose={onClose} size="lg" icon="fa-solid fa-link" title="Select Linked Proposal"
      footer={<button className="btn btn-light" onClick={onClose}>Close</button>}>
      <p className="small text-body-secondary mb-2">Approved NFAs for your operating unit (current and previous financial year). Pick one, or close and type your own reference / leave it blank.</p>
      <div className="input-group input-group-sm mb-2">
        <span className="input-group-text bg-white"><i className="fa-solid fa-magnifying-glass" /></span>
        <input className="form-control" placeholder="Search document no. or proposal" value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      {rows === null ? <LoadingBlock /> : list.length === 0 ? <EmptyState title="No approved proposals" message="Nothing approved for your OU in the current or previous financial year." /> : (
        <div className="list-group nfa-linked-list" style={{ maxHeight: '45vh', overflowY: 'auto' }}>
          {list.map((r) => (
            <button type="button" key={r.documentNo} className="list-group-item list-group-item-action"
              onClick={() => { onPick(r); onClose(); }}>
              <div className="d-flex justify-content-between align-items-start gap-2">
                <span className="fw-semibold text-primary">{r.documentNo}</span>
                <span className="badge bg-secondary-subtle text-secondary-emphasis">{r.year}</span>
              </div>
              <div className="small text-truncate-2">{r.proposalText}</div>
            </button>
          ))}
        </div>
      )}
    </Modal>
  );
}
