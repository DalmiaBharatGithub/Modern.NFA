import { useEffect, useRef, useState } from 'react';
import Modal from '../../components/common/Modal';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { routingService } from '../../services/routingService';
import { validateRestructure } from '../../utils/validators';
import { formatLacs, formatDate } from '../../utils/formatters';

const ACTIVITIES = [
  { value: 1, label: 'Swap Approver' }, { value: 2, label: 'Add Approver (After)' },
  { value: 3, label: 'Add Approver (Before)' }, { value: 4, label: 'Remove Approver' },
];
// Labels/placeholders per activity – legacy divDisplay()
const ACTIVITY_TEXT = {
  1: ['Present Approver E-Mail', 'New Approver E-Mail', 'Present Approver E-Mail', 'New Approver E-Mail'],
  2: ['Approver E-Mail', "Preceding Approver's e-mail", 'Approver E-Mail (to be added)', "Approver's e-mail after which you want to add"],
  3: ['Approver E-Mail', "Succeeding Approver's e-mail", 'Approver E-Mail (to be added)', "Approver's e-mail before which you want to add"],
  4: ['Approver E-Mail', '', 'Approver E-Mail You Want To Remove From Release Strategy', 'Not Required'],
};
const EMPTY = { activity: '', presentEmail: '', otherEmail: '' };
const routingKey = (r) => `${r.routingId}:${r.level}`;
const documentKey = (r) => `${r.nfaId}:${r.documentNo}`;

/** Table with a tick box per row and a select-all box in the header (single, multiple or all rows). */
function SelectTable({ rows, keyOf, selected, onChange, columns, emptyText }) {
  const allRef = useRef(null);
  const all = rows.length > 0 && rows.every((r) => selected.has(keyOf(r)));
  const some = rows.some((r) => selected.has(keyOf(r)));
  useEffect(() => { if (allRef.current) allRef.current.indeterminate = some && !all; }, [some, all]);

  const toggle = (k) => onChange((prev) => { const n = new Set(prev); if (n.has(k)) n.delete(k); else n.add(k); return n; });
  const toggleAll = () => onChange(all ? new Set() : new Set(rows.map(keyOf)));

  if (!rows.length) return <div className="text-muted small p-3">{emptyText}</div>;
  return (
    <div className="table-responsive" style={{ maxHeight: 280, overflowY: 'auto' }}>
      <table className="table table-sm nfa-table align-middle mb-0">
        <thead>
          <tr>
            <th scope="col" style={{ width: 36 }}>
              <input ref={allRef} type="checkbox" className="form-check-input" checked={all} onChange={toggleAll} aria-label="Select all rows" />
            </th>
            {columns.map((c) => <th key={c.key} scope="col" className={c.className}>{c.header}</th>)}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const k = keyOf(r);
            return (
              <tr key={k} className={selected.has(k) ? 'table-active' : undefined}>
                <td><input type="checkbox" className="form-check-input" checked={selected.has(k)} onChange={() => toggle(k)} aria-label="Select row" /></td>
                {columns.map((c) => <td key={c.key} className={c.className}>{c.render ? c.render(r) : r[c.key]}</td>)}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

const ROUTING_COLUMNS = [
  { key: 'business', header: 'Business' },
  { key: 'ou', header: 'OU' },
  { key: 'prGroup', header: 'PR Group', render: (r) => `${r.prgCode} – ${r.prGroup}` },
  { key: 'docTypeName', header: 'Document Type' },
  { key: 'budgetName', header: 'Budget' },
  { key: 'level', header: 'Level', render: (r) => <span className="nfa-level">L-{String(r.level).padStart(2, '0')}</span> },
  { key: 'amount', header: 'Amount (Lacs)', className: 'text-end', render: (r) => formatLacs(r.amount) },
  { key: 'routingId', header: 'Routing ID' },
];
const DOCUMENT_COLUMNS = [
  { key: 'nfaId', header: 'NFA ID' },
  { key: 'documentNo', header: 'Document No.' },
  { key: 'receivedOn', header: 'Received', render: (r) => (r.receivedOn ? formatDate(r.receivedOn) : '–') },
  { key: 'status', header: 'Status' },
];

/**
 * Switch approver (swap / add after / add before / remove).
 * Step 1: Search shows the approver's routing levels and documents; Step 2: the ticked rows are saved.
 */
export default function SwitchApproverModal({ show, onClose, onApplied }) {
  const toast = useToast();
  const confirm = useConfirm();
  const [form, setForm] = useState(EMPTY);
  const [preview, setPreview] = useState(null);
  const [selRoutings, setSelRoutings] = useState(new Set());
  const [selDocs, setSelDocs] = useState(new Set());
  const [busy, setBusy] = useState(null);

  useEffect(() => {
    if (show) { setForm(EMPTY); setPreview(null); setSelRoutings(new Set()); setSelDocs(new Set()); setBusy(null); }
  }, [show]);

  const change = (patch) => { setForm((f) => ({ ...f, ...patch })); setPreview(null); setSelRoutings(new Set()); setSelDocs(new Set()); };
  const act = Number(form.activity);
  const text = ACTIVITY_TEXT[act] || ['', '', '', ''];
  const label = ACTIVITIES.find((a) => a.value === act)?.label;

  const search = async () => {
    const err = validateRestructure(form);
    if (err) { toast.warning(err); return; }
    setBusy('search');
    try {
      const res = await routingService.restructurePreview(form);
      setPreview(res);
      setSelRoutings(new Set(res.routings.map(routingKey)));
      setSelDocs(new Set(res.documents.map(documentKey)));
      if (!res.routings.length && !res.documents.length) toast.info('No routing levels or documents found for this approver.');
    } catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  const removeBlocked = act === 4 && !!preview && preview.documents.length > 0;
  const nothingSelected = act === 4 ? selRoutings.size === 0 : selRoutings.size === 0 && selDocs.size === 0;

  const apply = async () => {
    if (removeBlocked) { toast.warning('Documents are pending with this approver. The approver can be removed only when no document is pending.'); return; }
    if (nothingSelected) { toast.warning('Please select at least one row and try again.'); return; }
    const ok = await confirm({
      title: label,
      message: `${label}: ${selRoutings.size} routing level(s)${act === 4 ? '' : ` and ${selDocs.size} document(s)`} will be updated. Continue?`,
      confirmText: 'Continue', tone: 'primary',
    });
    if (!ok) return;
    setBusy('apply');
    try {
      const msg = await routingService.restructureApply(
        form,
        preview.routings.filter((r) => selRoutings.has(routingKey(r))),
        act === 4 ? [] : preview.documents.filter((d) => selDocs.has(documentKey(d))),
      );
      toast.success(msg || 'All routing successfully restructured');
      onApplied?.();
      onClose();
    } catch (e) { toast.error(e); setBusy(null); }
  };

  return (
    <Modal show={show} onClose={onClose} size="xl" icon="fa-solid fa-right-left" title="Switch Approver" staticBackdrop
      footer={<>
        <button className="btn btn-light" onClick={onClose}>Close</button>
        <LoadingButton loading={busy === 'apply'} icon="fa-solid fa-check" onClick={apply} disabled={!preview || removeBlocked || nothingSelected}>
          {act === 4 ? 'Remove' : 'Save'}
        </LoadingButton>
      </>}>
      <div className="row g-3 align-items-end">
        <div className="col-12 col-md-4"><FormField label="Activity" required>
          <SelectInput value={form.activity} onChange={(v) => change({ activity: v, presentEmail: '', otherEmail: '' })} options={ACTIVITIES} placeholder="Select" /></FormField></div>
        {act > 0 && (
          <>
            <div className="col-12 col-md-4"><FormField label={<><i className="fa-solid fa-user me-1" />{text[0]}</>} required>
              <input type="email" className="form-control" autoComplete="off" placeholder={text[2]} value={form.presentEmail} onChange={(e) => change({ presentEmail: e.target.value })} /></FormField></div>
            {act !== 4 && (
              <div className="col-12 col-md-4"><FormField label={<><i className="fa-solid fa-user me-1" />{text[1]}</>} required>
                <input type="email" className="form-control" autoComplete="off" placeholder={text[3]} value={form.otherEmail} onChange={(e) => change({ otherEmail: e.target.value })} /></FormField></div>
            )}
            <div className="col-12">
              <LoadingButton loading={busy === 'search'} icon="fa fa-search" className="btn btn-outline-primary" onClick={search}>Search</LoadingButton>
            </div>
          </>
        )}
      </div>

      {preview && (
        <div className="mt-3">
          <div className="small text-muted mb-2"><i className="fa-solid fa-user-check me-1" />Showing data of <strong>{preview.approverName}</strong>
            {act === 2 || act === 3 ? ' (reference approver)' : ''}</div>

          <div className="fw-semibold mb-1">Routing <span className="text-muted fw-normal">({selRoutings.size} of {preview.routings.length} selected)</span></div>
          <SelectTable rows={preview.routings} keyOf={routingKey} selected={selRoutings} onChange={setSelRoutings}
            columns={ROUTING_COLUMNS} emptyText="This approver is not part of any active routing." />

          <div className="fw-semibold mt-3 mb-1">Approval documents <span className="text-muted fw-normal">({selDocs.size} of {preview.documents.length} selected)</span></div>
          <SelectTable rows={preview.documents} keyOf={documentKey} selected={selDocs} onChange={setSelDocs}
            columns={DOCUMENT_COLUMNS} emptyText="No documents found." />

          {act === 4 && (preview.documents.length > 0
            ? <div className="alert alert-danger small mt-3 mb-0"><i className="fa-solid fa-ban me-1" />Documents are pending with this approver, so the approver cannot be removed yet.</div>
            : <div className="alert alert-success small mt-3 mb-0"><i className="fa-solid fa-circle-check me-1" />No document is pending with this approver, so the selected routing levels can be removed.</div>)}
          {act === 1 && <div className="alert alert-warning small mt-3 mb-0"><i className="fa-solid fa-triangle-exclamation me-1" />Selected routing levels and documents are moved to the new approver.</div>}
          {(act === 2 || act === 3) && <div className="alert alert-warning small mt-3 mb-0"><i className="fa-solid fa-triangle-exclamation me-1" />The approver is added {act === 2 ? 'after' : 'before'} the reference approver in the selected routing levels and documents.</div>}
        </div>
      )}
    </Modal>
  );
}
