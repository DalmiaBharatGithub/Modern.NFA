import { useEffect, useMemo, useState } from 'react';
import Modal from '../../../components/common/Modal';
import FormField from '../../../components/common/FormField';
import { useToast } from '../../../context/ToastContext';
import { sanitizeNumber } from '../../../utils/validators';

const KINDS = ['OU approver', 'Unit approver', 'Universal approver'];

/**
 * Add / change an approver of a release strategy: a list of the OU approvers, the unit approvers of the OU and all universal approvers.
 * Approvers that are in the strategy already are not offered. askDoa: the document type has DoA, so the limit is asked; empty = 0.
 */
export default function ApproverPickModal({ show, approvers = [], excludeIds = [], title = 'Select approver', askDoa = false, amount = '', onPick, onClose }) {
  const toast = useToast();
  const [text, setText] = useState('');
  const [picked, setPicked] = useState('');
  const [doa, setDoa] = useState('');
  useEffect(() => { if (show) { setText(''); setPicked(''); setDoa(Number(amount) ? String(amount) : ''); } }, [show, amount]);

  const exclude = excludeIds.map(String).join(',');
  const shown = useMemo(() => {
    const out = new Set(exclude.split(','));
    const words = text.trim().toLowerCase();
    return approvers.filter((a) => !out.has(String(a.value)) && (!words || `${a.label} ${a.email || ''}`.toLowerCase().includes(words)));
  }, [approvers, exclude, text]);

  const save = () => {
    const a = shown.find((x) => String(x.value) === picked);
    if (!a) { toast.warning('Please select an approver from the list.'); return; }
    onPick({ value: a.value, label: a.label, name: a.name, code: a.code, approverActive: true, amount: askDoa ? Number(doa || 0) : undefined });
  };

  return (
    <Modal show={show} onClose={onClose} size="lg" icon="fa-solid fa-user-check" title={title}
      footer={<>
        <button className="btn btn-light" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" onClick={save}><i className="fa-solid fa-check me-1" />Save</button>
      </>}>
      <FormField label="Find" htmlFor="ap-find" help="Name, code or e-mail">
        <input id="ap-find" className="form-control" autoFocus autoComplete="off" value={text} onChange={(e) => { setText(e.target.value); setPicked(''); }} />
      </FormField>
      <FormField label={`Approver (${shown.length})`} required htmlFor="ap-list" help="OU approvers, unit approvers of the OU and universal approvers">
        <select id="ap-list" className="form-select" size={10} value={picked} onChange={(e) => setPicked(e.target.value)} onDoubleClick={save}>
          {/* Without this the browser marks the first person, and a click on that person changes nothing. */}
          <option value="" hidden />
          {KINDS.map((k) => {
            const rows = shown.filter((a) => (a.kind || 'OU approver') === k);
            return rows.length ? <optgroup key={k} label={`${k}s`}>{rows.map((a) => <option key={a.value} value={String(a.value)}>{`${a.label.split(' · ')[0]}${a.email ? ` – ${a.email}` : ''}`}</option>)}</optgroup> : null;
          })}
        </select>
      </FormField>
      {shown.length === 0 && <p className="small text-body-secondary">No approver found. An approver needs an approver user type in this OU, or the unit or universal approver flag, and must not be in the strategy already.</p>}
      {askDoa && (
        <FormField label="DoA Limit (Rs. Lacs)" htmlFor="ap-doa" help="This document type has DoA. Empty = 0.">
          <input id="ap-doa" className="form-control" inputMode="decimal" autoComplete="off" placeholder="0" value={doa} onChange={(e) => setDoa(sanitizeNumber(e.target.value))} />
        </FormField>
      )}
      <p className="small text-body-secondary mb-0"><i className="fa-solid fa-circle-info me-1" />The approver is put into the list. Use Save at the top of the page to store the release strategy.</p>
    </Modal>
  );
}
