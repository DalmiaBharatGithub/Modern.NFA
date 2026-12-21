import { useEffect, useState } from 'react';
import Modal from '../../../components/common/Modal';
import LoadingButton from '../../../components/common/LoadingButton';
import { useToast } from '../../../context/ToastContext';
import { routingService } from '../../../services/routingService';

/**
 * Change / add approver by e-mail (Release Strategy Edit Levels).
 * The e-mail must belong to an eligible approver of this OU and must not already be in the strategy.
 * title says whether we are changing a level's approver or adding a new level, and at which position.
 */
export default function ApproverPickModal({ show, ouId, excludeIds = [], title = 'Select approver', onPick, onClose }) {
  const toast = useToast();
  const [email, setEmail] = useState('');
  const [busy, setBusy] = useState(false);
  const [found, setFound] = useState(null);

  useEffect(() => { if (show) { setEmail(''); setFound(null); setBusy(false); } }, [show]);

  const exclude = new Set((excludeIds || []).map((x) => String(x)));

  const validate = async () => {
    const mail = email.trim();
    if (!mail) { toast.warning('Please enter the approver e-mail address.'); return; }
    setBusy(true); setFound(null);
    try {
      const a = await routingService.resolveApproverByEmail(Number(ouId), mail);
      if (exclude.has(String(a.value))) { toast.warning(`${a.name} is already an approver in this release strategy.`); return; }
      setFound(a);
    } catch (e) { toast.error(e?.message || e || 'This e-mail is not an approver of this operating unit.'); }
    finally { setBusy(false); }
  };

  const use = () => { if (found) { onPick({ value: found.value, label: found.label, name: found.name, code: found.code, approverActive: true }); } };

  return (
    <Modal show={show} onClose={onClose} size="lg" icon="fa-solid fa-user-check" title={title}
      footer={<>
        <button className="btn btn-light" onClick={onClose}>Cancel</button>
        {!found
          ? <LoadingButton loading={busy} icon="fa-solid fa-magnifying-glass" onClick={validate}>Validate e-mail</LoadingButton>
          : <LoadingButton icon="fa-solid fa-check" onClick={use}>Use this approver</LoadingButton>}
      </>}>
      <p className="text-body-secondary small mb-2">
        Enter the approver's e-mail address. The user must be an approver of this operating unit and must not already be in the list.
      </p>
      <div className="input-group">
        <span className="input-group-text"><i className="fa-regular fa-envelope" /></span>
        <input type="email" className="form-control" placeholder="approver@dalmiabharat.com" value={email} autoFocus
          onChange={(e) => { setEmail(e.target.value); setFound(null); }}
          onKeyDown={(e) => { if (e.key === 'Enter') validate(); }} />
      </div>
      {found && (
        <div className="alert alert-success mt-3 mb-0 d-flex align-items-center gap-2">
          <i className="fa-solid fa-circle-check" />
          <div><strong>{found.name}</strong> ({found.code}) · {found.kind}<br />
            <span className="small text-body-secondary">{found.email}</span></div>
        </div>
      )}
    </Modal>
  );
}
