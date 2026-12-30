import { useEffect, useState } from 'react';
import Modal from '../common/Modal';
import EmptyState from '../common/EmptyState';
import LoadingButton from '../common/LoadingButton';
import { LoadingBlock } from '../common/Loader';
import { useToast } from '../../context/ToastContext';

/**
 * Approval matrix picker (Site.Master custom_Approver / nfaApproval customApprover).
 * Selected order = approval level. Returns [{ ID, LVL, DOC }] exactly like legacy createJSON().
 */
export default function CustomApproverModal({ show, onClose, title = 'Select Approval Matrix (Custom Document)', loadCandidates, docType, onConfirm }) {
  const toast = useToast();
  const [candidates, setCandidates] = useState([]);
  const [selected, setSelected] = useState([]);
  const [loading, setLoading] = useState(false);
  const [saving, setSaving] = useState(false);
  const [q, setQ] = useState('');

  useEffect(() => {
    if (!show) return;
    setSelected([]); setQ(''); setLoading(true);
    loadCandidates().then(setCandidates).catch((e) => toast.error(e)).finally(() => setLoading(false));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [show]);

  const isSel = (u) => selected.some((s) => s.id === u.id);
  const add = (u) => !isSel(u) && setSelected((s) => [...s, u]);
  const removeAt = (i) => setSelected((s) => s.filter((_, x) => x !== i));
  const move = (i, d) => setSelected((s) => { const n = [...s]; const j = i + d; if (j < 0 || j >= n.length) return s; [n[i], n[j]] = [n[j], n[i]]; return n; });

  const confirm = async () => {
    if (!selected.length) { toast.warning('Please select at least one approver and try again.'); return; }
    setSaving(true);
    // Pass the chosen users (with names/levels) as a second argument so the caller can show them immediately.
    try {
      await onConfirm(
        selected.map((u, i) => ({ ID: u.id, LVL: i + 1, DOC: docType })),
        selected.map((u, i) => ({ id: u.id, level: i + 1, code: u.code, approver: u.name, status: 'Pending', actionFlag: 1 })),
      );
      onClose();
    }
    catch (e) { toast.error(e); } finally { setSaving(false); }
  };

  const list = candidates.filter((c) => `${c.name} ${c.code} ${c.designation}`.toLowerCase().includes(q.toLowerCase()));
  return (
    <Modal show={show} onClose={onClose} size="lg" icon="fa-solid fa-users" title={title}
      footer={<>
        <button type="button" className="btn btn-light" onClick={onClose}>Close</button>
        <LoadingButton loading={saving} icon="fa-solid fa-check" onClick={confirm}>OK</LoadingButton>
      </>}>
      <div className="row g-3">
        <div className="col-12 col-md-7">
          <h6 className="text-uppercase small text-body-secondary">Approvers</h6>
          <input className="form-control form-control-sm mb-2" placeholder="Search approver…" value={q} onChange={(e) => setQ(e.target.value)} />
          {loading ? <LoadingBlock rows={4} /> : (
            <div className="list-group nfa-scroll-list">
              {list.map((u) => (
                <button key={u.id} type="button" className="list-group-item list-group-item-action d-flex justify-content-between align-items-center" disabled={isSel(u)} onClick={() => add(u)}>
                  <span><i className="fa-regular fa-user me-2 text-primary" />{u.name}<span className="small text-body-secondary ms-2">{u.designation} · {u.code}</span></span>
                  <i className={`fa-solid ${isSel(u) ? 'fa-check text-success' : 'fa-plus text-body-secondary'}`} />
                </button>
              ))}
            </div>
          )}
        </div>
        <div className="col-12 col-md-5">
          <h6 className="text-uppercase small text-body-secondary">Selected (approval order)</h6>
          {selected.length === 0 ? <EmptyState icon="fa-solid fa-user-plus" title="No approver selected" message="Click an approver to add." /> : (
            <ol className="list-group list-group-numbered">
              {selected.map((u, i) => (
                <li key={u.id} className="list-group-item d-flex justify-content-between align-items-center gap-2">
                  <span className="me-auto text-truncate">{u.name}</span>
                  <div className="btn-group btn-group-sm">
                    <button type="button" className="btn btn-light" aria-label="Move up" onClick={() => move(i, -1)}><i className="fa-solid fa-arrow-up" /></button>
                    <button type="button" className="btn btn-light" aria-label="Move down" onClick={() => move(i, 1)}><i className="fa-solid fa-arrow-down" /></button>
                    <button type="button" className="btn btn-light text-danger" aria-label="Remove" onClick={() => removeAt(i)}><i className="fa-solid fa-xmark" /></button>
                  </div>
                </li>
              ))}
            </ol>
          )}
        </div>
      </div>
    </Modal>
  );
}
