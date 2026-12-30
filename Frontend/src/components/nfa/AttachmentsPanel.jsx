import { useRef, useState } from 'react';
import DataTable from '../common/DataTable';
import LoadingButton from '../common/LoadingButton';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { attachmentService } from '../../services/attachmentService';
import { validateAttachment } from '../../utils/validators';
import { ATTACHMENT_RULES } from '../../utils/constants';
import { formatDate } from '../../utils/formatters';

/** Attachments tab: upload (with legacy type/size rules), download and delete. owner: only files of this user can be deleted. */
export default function AttachmentsPanel({ documentNo, files = [], loading, onChanged, locked, lockMessage, owner }) {
  const toast = useToast();
  const confirm = useConfirm();
  const fileRef = useRef(null);
  const [desc, setDesc] = useState('');
  const [file, setFile] = useState(null);
  const [progress, setProgress] = useState(0);
  const [busy, setBusy] = useState(false);
  const totalMb = files.reduce((s, f) => s + Number(f.sizeMb || 0), 0);

  const upload = async () => {
    if (locked) { toast.error(lockMessage); return; }
    const err = validateAttachment(file, desc, totalMb);
    if (err) { toast.warning(err); return; }
    setBusy(true); setProgress(0);
    try {
      await attachmentService.upload({ file, description: desc.trim(), documentNo }, setProgress);
      toast.success(`"${file.name}" uploaded successfully.`);
      setDesc(''); setFile(null); if (fileRef.current) fileRef.current.value = '';
      onChanged?.();
    } catch (e) { toast.error(e); } finally { setBusy(false); setProgress(0); }
  };

  const remove = async (f) => {
    if (locked) { toast.error(lockMessage); return; }
    if (!(await confirm({ title: 'Delete attachment', message: `Delete "${f.fileName}"? This cannot be undone.`, confirmText: 'Delete' }))) return;
    try { await attachmentService.remove(f.id); toast.success('Attachment deleted.'); onChanged?.(); } catch (e) { toast.error(e); }
  };

  return (
    <div>
      <div className="nfa-upload-box">
        <div className="row g-2 align-items-end">
          <div className="col-12 col-lg-5">
            <label className="form-label" htmlFor="attDesc">Description <span className="text-danger">*</span></label>
            <input id="attDesc" className="form-control" maxLength={ATTACHMENT_RULES.maxDescriptionLength} placeholder="Give a description about the file (max 200 characters)"
              value={desc} onChange={(e) => setDesc(e.target.value)} disabled={locked} autoComplete="off" />
          </div>
          <div className="col-12 col-md-8 col-lg-5">
            <label className="form-label" htmlFor="attFile">File</label>
            <input id="attFile" ref={fileRef} type="file" className="form-control" disabled={locked}
              accept={ATTACHMENT_RULES.allowedExtensions.map((x) => '.' + x).join(',')} onChange={(e) => setFile(e.target.files?.[0] || null)} />
          </div>
          <div className="col-12 col-md-4 col-lg-2 d-grid">
            <LoadingButton loading={busy} icon="fa-solid fa-cloud-arrow-up" className="btn btn-primary" onClick={upload} disabled={locked}>Upload</LoadingButton>
          </div>
        </div>
        {busy && <div className="progress mt-2" style={{ height: 6 }}><div className="progress-bar progress-bar-striped progress-bar-animated" style={{ width: `${progress}%` }} /></div>}
        <div className="form-text mt-2">
          <i className="fa-solid fa-circle-info me-1" />Allowed: {ATTACHMENT_RULES.allowedExtensions.join(', ')} · Max {ATTACHMENT_RULES.maxFileMb} MB per file and {ATTACHMENT_RULES.maxTotalMb} MB in total
          · Used: <strong>{totalMb.toFixed(2)} MB</strong>
        </div>
      </div>
      <DataTable
        loading={loading} rows={files} rowKey={(r) => r.id} searchable={false} pageSize={8}
        emptyTitle="No attachments" emptyMessage="Upload supporting documents for this NFA." emptyIcon="fa-solid fa-paperclip"
        columns={[
          { key: 'serial', header: 'SLN', className: 'text-nowrap' },
          { key: 'description', header: 'Description' },
          { key: 'fileName', header: 'File Name', render: (r) => <span className="text-break"><i className="fa-regular fa-file me-1 text-body-secondary" />{r.fileName}</span> },
          { key: 'createdBy', header: 'Created By', hideOnMobile: true },
          { key: 'createdOn', header: 'Date', render: (r) => formatDate(r.createdOn) },
          { key: 'sizeMb', header: 'Size', render: (r) => `${Number(r.sizeMb).toFixed(2)} MB` },
          { key: 'actions', header: '', sortable: false, className: 'text-end text-nowrap', render: (r) => (
            <div className="btn-group btn-group-sm">
              <button type="button" className="btn btn-outline-primary" title="Download" onClick={() => attachmentService.download(r).catch((e) => toast.error(e))}><i className="fa-solid fa-download" /></button>
              <button type="button" className="btn btn-outline-danger" title="Delete" disabled={locked || (owner && String(r.createdBy).toLowerCase() !== owner.toLowerCase())} onClick={() => remove(r)}><i className="fa-regular fa-trash-can" /></button>
            </div>
          ) },
        ]}
      />
    </div>
  );
}
