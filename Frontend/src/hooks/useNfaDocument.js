import { useCallback, useEffect, useState } from 'react';
import { nfaService } from '../services/nfaService';
import { attachmentService } from '../services/attachmentService';
import { useToast } from '../context/ToastContext';
import { useConfirm } from '../context/ConfirmContext';
import { editLockMessage } from '../utils/validators';
import { DOC_STATUS } from '../utils/constants';
import { htmlToText } from '../utils/plainText';

const NO_RELATED = { loading: false, approvals: [], returnLog: [], collaborations: [] };
/** Documents written with the old rich-text editor hold HTML: the form shows and saves plain text. */
const plainForm = (f) => Object.fromEntries(Object.entries(f || {}).map(([k, v]) => [k, typeof v === 'string' ? htmlToText(v) : v]));

/**
 * Shared state machine for every "compose" screen (F1311461518131 + 4 commercial screens):
 * My-NFA list, load/view/edit, attachments, approvals, clarifications, collaborations, draft/submit/delete.
 */
export function useNfaDocument({ screen, nfaType, custom = false, emptyForm }) {
  const toast = useToast();
  const confirm = useConfirm();
  const [form, setForm] = useState(emptyForm);
  const [meta, setMeta] = useState({ documentNo: '', status: null, returnFlag: 0, mode: 'new' }); // mode: new | edit | view
  const [myDocs, setMyDocs] = useState({ loading: true, rows: [] });
  const [files, setFiles] = useState({ loading: false, rows: [] });
  const [related, setRelated] = useState(NO_RELATED);
  const [busy, setBusy] = useState(null); // 'draft' | 'submit' | 'load'

  const lockMessage = meta.mode === 'view' ? 'Document is opened in view mode.' : editLockMessage(meta.status, meta.returnFlag);
  const locked = !!lockMessage;

  const loadMyDocs = useCallback(() => {
    setMyDocs((s) => ({ ...s, loading: true }));
    return nfaService.myDocuments(screen, nfaType, custom).then((rows) => setMyDocs({ loading: false, rows })).catch((e) => { toast.error(e); setMyDocs({ loading: false, rows: [] }); });
  }, [screen, nfaType, custom, toast]);

  const loadFiles = useCallback((no) => {
    setFiles((s) => ({ ...s, loading: true }));
    return attachmentService.list(no).then((rows) => setFiles({ loading: false, rows })).catch(() => setFiles({ loading: false, rows: [] }));
  }, []);

  const loadRelated = useCallback((no) => {
    if (!no) { setRelated(NO_RELATED); return Promise.resolve(); }
    setRelated((s) => ({ ...s, loading: true }));
    return Promise.all([nfaService.approvals(no), nfaService.returnLog(no), nfaService.collaborations(no)])
      .then(([approvals, returnLog, collaborations]) => setRelated({ loading: false, approvals, returnLog, collaborations }))
      .catch((e) => { toast.error(e); setRelated((s) => ({ ...s, loading: false })); });
  }, [toast]);

  useEffect(() => { loadMyDocs(); loadFiles(''); }, [loadMyDocs, loadFiles]);

  const reset = useCallback(() => {
    setForm(emptyForm);
    setMeta({ documentNo: '', status: null, returnFlag: 0, mode: 'new' });
    // Clear any previously staged (un-linked) uploads so the new NFA's attachment tab starts clean, then reload.
    setFiles({ loading: true, rows: [] });
    attachmentService.discardPending().catch(() => {}).finally(() => loadFiles(''));
    loadRelated('');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loadFiles, loadRelated]);

  const open = useCallback(async (doc, mode) => {
    setBusy('load');
    try {
      const d = await nfaService.details(doc.documentNo);
      setForm({ ...emptyForm, ...plainForm(d.form) });
      setMeta({ documentNo: d.documentNo, status: d.status, returnFlag: Number(d.returnStatus || 0), mode });
      await Promise.all([loadFiles(d.documentNo), loadRelated(d.documentNo)]);
      toast.info(`${d.documentNo} opened in ${mode} mode.`);
    } catch (e) { toast.error(e); } finally { setBusy(null); }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loadFiles, loadRelated, toast]);

  const saveDraft = useCallback(async (payload) => {
    setBusy('draft');
    try {
      const res = await nfaService.saveDraft({ ...payload, screen, documentNo: meta.documentNo });
      setMeta((m) => ({ ...m, documentNo: res.documentNo, status: res.status ?? DOC_STATUS.DRAFT, mode: 'edit' }));
      toast.success(`NFA ${res.documentNo} saved as draft.`);
      loadMyDocs(); loadFiles(res.documentNo); loadRelated(res.documentNo);
      return res;
    } catch (e) { toast.error(e); return null; } finally { setBusy(null); }
  }, [screen, meta.documentNo, toast, loadMyDocs, loadFiles, loadRelated]);

  const submit = useCallback(async (payload, { requireDraft = false, replyText, resubmitToId } = {}) => {
    if (requireDraft && !meta.documentNo) { toast.warning('Error encountered submitting NFA. Please check NFA number and try again'); return null; }
    // A re-submission was confirmed in the reply window.
    if (!meta.returnFlag && !(await confirm({ title: 'Submit NFA', message: 'Submit this NFA for approval? You cannot modify it while it is in transit.', confirmText: 'Submit', tone: 'primary' }))) return null;
    setBusy('submit');
    try {
      let no = meta.documentNo;
      if (!no) { const r = await nfaService.saveDraft({ ...payload, screen }); no = r.documentNo; }
      const res = meta.returnFlag ? await nfaService.resubmit(no, replyText, payload, resubmitToId) : await nfaService.submit(no, payload);
      setMeta((m) => ({ ...m, documentNo: no, status: res.status, returnFlag: 0, mode: 'view' }));
      toast.success(`NFA ${no} submitted for approval.`);
      loadMyDocs(); loadRelated(no);
      return res;
    } catch (e) { toast.error(e); return null; } finally { setBusy(null); }
  }, [meta, screen, confirm, toast, loadMyDocs, loadRelated]);

  const remove = useCallback(async (doc) => {
    if (!(await confirm({ title: 'Delete NFA', message: `Delete ${doc.documentNo}? The document will be moved to the bin.`, confirmText: 'Delete' }))) return;
    try {
      await nfaService.remove(doc.documentNo);
      toast.success(`${doc.documentNo} deleted.`);
      if (doc.documentNo === meta.documentNo) reset();
      loadMyDocs();
    } catch (e) { toast.error(e); }
  }, [confirm, toast, meta.documentNo, reset, loadMyDocs]);

  return {
    form, setForm, meta, locked, lockMessage, busy, myDocs, files, related,
    reset, open, saveDraft, submit, remove,
    reloadFiles: () => loadFiles(meta.documentNo),
  };
}
