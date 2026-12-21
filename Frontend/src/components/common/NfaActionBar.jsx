import LoadingButton from '../common/LoadingButton';
import StatusBadge from '../common/StatusBadge';
import { effectiveStatus } from '../../utils/constants';

/** Draft / Submit / Print / New / My NFAs toolbar shared by all compose screens. */
export default function NfaActionBar({ meta, busy, locked, canCreate = true, onDraft, onSubmit, onPrint, onNew, onMyNfa, canSubmit = true, canDraft = true }) {
  return (
    <div className="nfa-actionbar">
      <button type="button" className="btn btn-outline-secondary" onClick={onMyNfa} title="My NFAs"><i className="fa-solid fa-folder-tree" /><span className="d-none d-sm-inline ms-1">My NFAs</span></button>
      {meta.documentNo && <StatusBadge status={meta.status == null ? 0 : effectiveStatus(meta.status, meta.returnFlag)} />}
      {meta.mode === 'view' && <span className="badge text-bg-light border"><i className="fa-regular fa-eye me-1" />View only</span>}
      <div className="ms-auto d-flex flex-wrap gap-2">
        <LoadingButton loading={busy === 'draft'} icon="fa-regular fa-floppy-disk" className="btn btn-outline-primary" onClick={onDraft} disabled={locked || !!busy || !canCreate || !canDraft}>Save Draft</LoadingButton>
        <LoadingButton loading={busy === 'submit'} icon="fa-solid fa-paper-plane" className="btn btn-primary" onClick={onSubmit} disabled={locked || !!busy || !canCreate || !canSubmit} title={canSubmit ? undefined : 'Save as draft first; the approval grid needs more than one row'}>Submit</LoadingButton>
        <button type="button" className="btn btn-outline-secondary" onClick={onPrint} title="Open print preview"><i className="fa-solid fa-print" /><span className="d-none d-md-inline ms-1">Print Preview</span></button>
        <button type="button" className="btn btn-outline-secondary" onClick={onNew} title="New NFA"><i className="fa-regular fa-file" /><span className="d-none d-md-inline ms-1">New</span></button>
      </div>
    </div>
  );
}
