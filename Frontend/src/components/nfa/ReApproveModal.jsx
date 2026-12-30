import { useCallback, useEffect, useState } from 'react';
import Modal from '../common/Modal';
import TabNav from '../common/TabNav';
import LoadingButton from '../common/LoadingButton';
import FormField, { SelectInput } from '../common/FormField';
import PlainTextArea from '../common/PlainTextArea';
import { LoadingBlock } from '../common/Loader';
import AttachmentsPanel from './AttachmentsPanel';
import ReturnChainPicker, { defaultReceiver } from './ReturnChainPicker';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { approvalService } from '../../services/approvalService';
import { attachmentService } from '../../services/attachmentService';
import { nfaService } from '../../services/nfaService';
import { GAIN_TYPES, TERMS } from '../../utils/constants';
import { htmlToText } from '../../utils/plainText';
import { reviewTextError, sanitizeNumber } from '../../utils/validators';

const COMMERCIAL = ['CS', 'PB', 'CRM', 'FUEL'];     // NDM_INITIALS of the commercial pages: subject + one description, no payback
const DESCRIPTION = [
  ['objective', 'Objective & Background'], ['businessChallenge', 'Business Challenge'], ['proposal', 'Proposal'],
  ['requiredApproval', 'Required Approval'], ['consequences', 'In-tangible Benefits'],
];
const GENERAL_FIELDS = ['title', 'cost', 'linkedProposal', 'budgetDetails', ...DESCRIPTION.map(([k]) => k),
  'totalGain', 'gainType', 'gainTerm', 'capexRoiGain', 'clinkerGain', 'cementGain'];
const COMMERCIAL_FIELDS = ['subject', 'cost', 'priceIncrease', 'linkedProposal', 'description'];
const text = (v) => (v === null || v === undefined ? '' : htmlToText(String(v)));

/**
 * NFA that was returned to an approver: answer the return text, change proposal / description / payback / attachments if needed,
 * choose the receiver in the return chain and approve again. Only changed fields are sent.
 */
export default function ReApproveModal({ row, onClose, onDone }) {
  const { user } = useAuth();
  const toast = useToast();
  const confirm = useConfirm();
  const [tab, setTab] = useState('reply');
  const [state, setState] = useState({ loading: true });     // { loading, chain, original }
  const [form, setForm] = useState({});
  const [files, setFiles] = useState({ loading: true, rows: [] });
  const [reply, setReply] = useState('');
  const [receiver, setReceiver] = useState(null);
  const [saving, setSaving] = useState(false);
  const no = row?.documentNo;
  const commercial = COMMERCIAL.includes(String(row?.initials || '').trim().toUpperCase());

  const loadFiles = useCallback(() => {
    if (!no) return;
    setFiles((f) => ({ ...f, loading: true }));
    attachmentService.list(no).then((rows) => setFiles({ loading: false, rows })).catch((e) => { toast.error(e); setFiles({ loading: false, rows: [] }); });
  }, [no, toast]);

  useEffect(() => {
    if (!no) return undefined;
    let live = true;
    setTab('reply'); setReply(''); setSaving(false); setState({ loading: true });
    Promise.all([nfaService.returnChain(no), nfaService.details(no)]).then(([chain, d]) => {
      if (!live) return;
      const original = Object.fromEntries((commercial ? COMMERCIAL_FIELDS : GENERAL_FIELDS).map((k) => [k, text(d.form?.[k])]));
      setForm(original); setReceiver(defaultReceiver(chain)); setState({ loading: false, chain, original });
    }).catch((e) => { if (live) { toast.error(e); onClose(); } });
    loadFiles();
    return () => { live = false; };
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [no]);

  const set = (k) => (v) => setForm((f) => ({ ...f, [k]: v }));
  const changed = state.original ? Object.keys(form).filter((k) => k !== 'cost' && form[k] !== state.original[k]) : [];
  const has = (keys) => (changed.some((k) => keys.includes(k)) ? '•' : undefined);
  const titleKey = commercial ? 'subject' : 'title';

  const save = async () => {
    const err = reviewTextError(reply, 'reply to the return text');
    if (err) { toast.warning(err); setTab('reply'); return; }
    if (changed.includes(titleKey) && form[titleKey].trim().length <= 15) { toast.warning('Please provide proposal title (minimum 16 characters) & try again.'); setTab('proposal'); return; }
    const name = state.chain.steps.find((s) => s.approverId === receiver)?.name;
    if (!(await confirm({ title: 'Re-approve NFA', message: `Re-approve ${no}${name ? ` and send it to ${name}` : ''}?${changed.length ? ` ${changed.length} changed field(s) will be saved.` : ''}`, confirmText: 'Re-Approve', tone: 'primary' }))) return;
    setSaving(true);
    try {
      await approvalService.reApprove(row.nfaId, { screen: 'approval', documentNo: no, replyText: reply.trim(), resubmitToId: receiver, ...Object.fromEntries(changed.map((k) => [k, form[k]])) });
      toast.success(`${no} re-approved${name ? ` and sent to ${name}` : ''}.`);
      onDone();
    } catch (e) { toast.error(e); setSaving(false); }
  };

  const tabs = [
    { key: 'reply', label: 'Reply', icon: 'fa-solid fa-reply' },
    { key: 'proposal', label: 'Proposal', icon: 'fa-regular fa-file-lines', badge: has([titleKey, 'linkedProposal', 'budgetDetails', 'priceIncrease']) },
    { key: 'description', label: 'Description', icon: 'fa-solid fa-align-left', badge: has(['description', ...DESCRIPTION.map(([k]) => k)]) },
    ...(commercial ? [] : [{ key: 'gain', label: 'Payback', icon: 'fa-solid fa-scale-balanced', badge: has(['totalGain', 'gainType', 'gainTerm', 'capexRoiGain', 'clinkerGain', 'cementGain']) }]),
    { key: 'attachments', label: 'Attachments', icon: 'fa-solid fa-paperclip', badge: files.rows.length },
  ];
  const num = (k, label, placeholder) => <div className="col-12 col-sm-6"><FormField label={label} htmlFor={`ra-${k}`}><input id={`ra-${k}`} className="form-control" inputMode="decimal" placeholder={placeholder} value={form[k]} onChange={(e) => set(k)(sanitizeNumber(e.target.value))} /></FormField></div>;
  const pick = (k, label, options) => <div className="col-12 col-sm-6"><FormField label={label} htmlFor={`ra-${k}`}><SelectInput id={`ra-${k}`} value={form[k]} onChange={set(k)} options={options} placeholder="Select One" /></FormField></div>;

  return (
    <Modal show={!!row} onClose={onClose} size="xl" icon="fa-solid fa-reply" title={`Re-approve · ${no || ''}`}
      footer={<>
        {changed.length > 0 && <span className="small text-body-secondary me-auto">{changed.length} changed field(s) are saved with the re-approval.</span>}
        <button type="button" className="btn btn-light" onClick={onClose}>Close</button>
        <LoadingButton loading={saving} disabled={state.loading} icon="fa-solid fa-square-check" className="btn btn-success" onClick={save}>Re-Approve</LoadingButton>
      </>}>
      {state.loading ? <LoadingBlock rows={5} /> : (
        <>
          {state.chain.question && <div className="alert alert-warning py-2"><strong><i className="fa-solid fa-rotate-left me-1" />{state.chain.returnedBy} returned it to you:</strong> {state.chain.question}</div>}
          <TabNav tabs={tabs} active={tab} onChange={setTab} />
          <div className="pt-3">
            {tab === 'reply' && (
              <>
                <FormField label="Reply to the return text" required htmlFor="ra-reply" help="At least 10 characters and two words. It is shown in the Clarification tab.">
                  <PlainTextArea id="ra-reply" value={reply} onChange={setReply} placeholder="Answer the return text" minHeight={110} />
                </FormField>
                <div className="mt-3"><ReturnChainPicker chain={state.chain} value={receiver} onChange={setReceiver} /></div>
              </>
            )}
            {tab === 'proposal' && (
              <div className="row g-3">
                <div className="col-12"><FormField label={commercial ? 'Subject' : 'Title'} required htmlFor="ra-title" counter={`${form[titleKey].length}/150`}><input id="ra-title" className="form-control" maxLength={150} value={form[titleKey]} onChange={(e) => set(titleKey)(e.target.value)} autoComplete="off" /></FormField></div>
                <div className="col-12 col-sm-6"><FormField label="Cost [Lacs (₹)]" htmlFor="ra-cost" help="The value cannot be changed after submission."><input id="ra-cost" className="form-control" value={form.cost} disabled readOnly /></FormField></div>
                {commercial && num('priceIncrease', 'Price Increase [%]', 'Percentage (%)')}
                <div className="col-12 col-sm-6"><FormField label="Linked Proposal" htmlFor="ra-link"><input id="ra-link" className="form-control" value={form.linkedProposal} onChange={(e) => set('linkedProposal')(e.target.value)} autoComplete="off" /></FormField></div>
                {!commercial && <div className="col-12"><FormField label="Budget Details" htmlFor="ra-budget"><PlainTextArea id="ra-budget" value={form.budgetDetails} onChange={set('budgetDetails')} minHeight={90} /></FormField></div>}
              </div>
            )}
            {tab === 'description' && (commercial
              ? <FormField label="Description" required htmlFor="ra-desc"><PlainTextArea id="ra-desc" value={form.description} onChange={set('description')} minHeight={180} /></FormField>
              : DESCRIPTION.map(([k, label]) => <FormField key={k} label={label} htmlFor={`ra-${k}`} className="mb-3"><PlainTextArea id={`ra-${k}`} value={form[k]} onChange={set(k)} minHeight={80} /></FormField>))}
            {tab === 'gain' && (
              <div className="row g-3">
                {num('totalGain', 'Lacs (₹) / Year', 'Lacs (₹)')}{pick('gainType', 'Gain Type', GAIN_TYPES)}{pick('gainTerm', 'Term', TERMS)}
                {num('capexRoiGain', 'ROI (Month)', '')}{num('clinkerGain', 'Clinker (Rs./MT)', 'Rs./MT')}{num('cementGain', 'Cement (Rs./MT)', 'Rs./MT')}
              </div>
            )}
            {tab === 'attachments' && <><p className="small text-body-secondary">Files are saved at once. You can delete only files that you uploaded.</p><AttachmentsPanel documentNo={no} files={files.rows} loading={files.loading} onChanged={loadFiles} owner={user?.userName || ' '} /></>}
          </div>
        </>
      )}
    </Modal>
  );
}
