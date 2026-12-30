import { useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import TabNav from '../../components/common/TabNav';
import FormField, { SelectInput } from '../../components/common/FormField';
import PlainTextArea from '../../components/common/PlainTextArea';
import { LoadingOverlay } from '../../components/common/Loader';
import NfaActionBar from '../../components/nfa/NfaActionBar';
import MyNfaDrawer from '../../components/nfa/MyNfaDrawer';
import AttachmentsPanel from '../../components/nfa/AttachmentsPanel';
import ApprovalsTable from '../../components/nfa/ApprovalsTable';
import CommTab from '../../components/nfa/CommTab';
import ThreadTable from '../../components/nfa/ThreadTable';
import ClarificationTab, { openReturnRemark } from '../../components/nfa/ClarificationTab';
import CustomApproverModal from '../../components/nfa/CustomApproverModal';
import ReportPreviewModal from '../../components/nfa/ReportPreviewModal';
import ReturnReplyModal from '../../components/nfa/ReturnReplyModal';
import LinkedProposalModal from '../../components/nfa/LinkedProposalModal';
import ActivityLogTab from '../../components/nfa/ActivityLogTab';
import PlainText from '../../components/common/PlainText';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { useNfaDocument } from '../../hooks/useNfaDocument';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { lookupService } from '../../services/lookupService';
import { nfaService } from '../../services/nfaService';
import { validateComposeNfa, sanitizeNumber, sanitizeInteger } from '../../utils/validators';
import { lakhAmountToWords } from '../../utils/numberToWords';
import { BUDGET_PLAN, DOC_STATUS, GAIN_TYPES, TERMS, YES_NO } from '../../utils/constants';
import { todayIso, formatLacs } from '../../utils/formatters';

const SCREEN = 'F1311461518131';
// General NFA has two entries on the same screen: CAPEX (NFA type 1) and OPEX (NFA type 2)
const CATEGORIES = {
  capex: { nfaType: 1, label: 'CAPEX NFA', subtitle: 'Capital Expenditure Notes For Approval' },
  opex: { nfaType: 2, label: 'OPEX NFA', subtitle: 'Operating Expenditure Notes For Approval' },
  custom: { nfaType: 1, label: 'Custom NFA', subtitle: 'Notes For Approval with a custom approver route' },
};
const EMPTY = {
  budget: '1', docType: '', title: '', cost: '', linkedProposal: '', budgetDetails: '',
  objective: '', businessChallenge: '', proposal: '', requiredApproval: '', consequences: '',
  totalGain: '', gainType: '', gainTerm: '', clinkerGain: '', cementGain: '', capexRoiGain: '',
  totalLoss: '', lossType: '', lossTerm: '', clinkerLoss: '', cementLoss: '', lossReversible: '', timelineYear: '', timelineMonth: '', timelineDays: '', capexRoiLoss: '',
  customApprovers: [],
};
const DESCRIPTION_SECTIONS = [
  ['objective', 'Objective & Background', 'fa-solid fa-bullseye'],
  ['businessChallenge', 'Business Challenge', 'fa-solid fa-mountain'],
  ['proposal', 'Proposal', 'fa-regular fa-lightbulb'],
  ['requiredApproval', 'Required Approval', 'fa-solid fa-stamp'],
  ['consequences', 'In-tangible Benefits', 'fa-solid fa-seedling'],
];

/** Replaces F1311461518131.aspx – General NFA (CAPEX / OPEX). */
export default function ComposeNfaPage({ category = 'capex', perms = {} }) {
  const cat = CATEGORIES[category] || CATEGORIES.capex;
  useDocumentTitle(cat.label);
  const { user } = useAuth();
  const toast = useToast();
  const doc = useNfaDocument({ screen: SCREEN, nfaType: cat.nfaType, custom: category === 'custom', emptyForm: EMPTY });
  const { form, setForm, meta, locked } = doc;
  const [tab, setTab] = useState('proposal');
  const [docTypes, setDocTypes] = useState([]);
  const [drawer, setDrawer] = useState(false);
  const [customOpen, setCustomOpen] = useState(false);
  const [linkedOpen, setLinkedOpen] = useState(false);
  const [customRows, setCustomRows] = useState([]); // chosen custom approvers shown in the Approval tab
  const [printNo, setPrintNo] = useState(null);
  const [replyOpen, setReplyOpen] = useState(false);
  const [routing, setRouting] = useState({ loading: false, rows: [] });
  const [routingInfo, setRoutingInfo] = useState(undefined); // undefined = loading / no type; { routingId, maxAmount, isDoa }
  const [openSection, setOpenSection] = useState('objective');
  const [activity, setActivity] = useState(null); // workflow audit + return history (Activity Log tab + return banner)

  useEffect(() => {
    // Custom types may belong to CAPEX or OPEX, so the Custom NFA page reads both.
    const types = category === 'custom' ? [1, 2] : [cat.nfaType];
    Promise.all(types.map((nfaType) => lookupService.documentTypes({ screen: SCREEN, nfaType })))
      .then((lists) => setDocTypes(lists.flat().filter((t, i, all) => all.findIndex((x) => x.value === t.value) === i))).catch((e) => toast.error(e));
  }, [toast, category, cat.nfaType]);

  // Deep-link from the dashboard "Pending action tasks" (Requirement 3): ?doc=NNN opens that document, in
  // edit mode for a returned document so the creator can change and resubmit it. Guarded so it runs once.
  const [searchParams] = useSearchParams();
  const openedDeepLink = useRef('');
  useEffect(() => {
    const dn = searchParams.get('doc');
    if (!dn || openedDeepLink.current === dn || meta.documentNo === dn) return;
    openedDeepLink.current = dn;
    doc.open({ documentNo: dn }, searchParams.get('mode') === 'edit' ? 'edit' : 'view');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [searchParams]);

  // Load the activity log once per document (feeds the Activity Log tab and the persistent return banner).
  useEffect(() => {
    if (!meta.documentNo) { setActivity(null); return; }
    let alive = true;
    nfaService.activity(meta.documentNo)
      .then((res) => { if (alive) setActivity(res.data || res); })
      .catch(() => { if (alive) setActivity(null); });
    return () => { alive = false; };
  }, [meta.documentNo]);
  const activeReturn = activity?.returns?.find((r) => r.status === 'ACTIVE') || null;

  // Send a reminder e-mail to the approver currently holding the document; refresh the activity log after.
  const [remindingId, setRemindingId] = useState(null);
  const remind = async (row) => {
    setRemindingId(row.id);
    try {
      await nfaService.remind(meta.documentNo, row.id);
      toast.success(`Reminder e-mail sent to ${row.approver}.`);
      const res = await nfaService.activity(meta.documentNo).catch(() => null);
      if (res) setActivity(res.data || res);
    } catch (e) { toast.error(e); } finally { setRemindingId(null); }
  };

  const isCustomCategory = category === 'custom';
  // Custom NFA shows ONLY custom document types (NDT_CUSTOM_NFA > 0); standard CAPEX/OPEX shows ONLY the
  // non-custom types. So a custom type never appears under CAPEX/OPEX and vice-versa. No fallback to the full list.
  const typeOptions = useMemo(() => docTypes.filter((t) => (isCustomCategory ? t.isCustom : !t.isCustom)), [isCustomCategory, docTypes]);
  // Auto-select the single Custom type so the creator doesn't have to pick it.
  useEffect(() => {
    if (isCustomCategory && !form.docType && typeOptions.length === 1) set('docType')(String(typeOptions[0].value));
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isCustomCategory, typeOptions, form.docType]);
  // Custom NFA is always Non-Budgeted (plan 2) and the Plan field is locked.
  useEffect(() => {
    if (isCustomCategory && String(form.budget) !== '2') set('budget')('2');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isCustomCategory, form.budget]);

  const selectedType = useMemo(() => docTypes.find((t) => String(t.value) === String(form.docType)), [docTypes, form.docType]);
  // A custom route is in play for the Custom NFA screen, a type flagged custom, or once approvers are picked.
  const usingCustom = isCustomCategory || !!selectedType?.isCustom || form.customApprovers.length > 0;
  const isRoiCapex = selectedType?.label === 'ROI CAPEX';
  const set = (k) => (v) => setForm((f) => ({ ...f, [k]: v }));
  const setNum = (k, len = 10) => (e) => set(k)(sanitizeNumber(e.target.value, len));

  // Show the release strategy preview until the draft enters the approval workflow.
  const isDraft = !meta.documentNo || Number(meta.status) === DOC_STATUS.DRAFT;
  useEffect(() => {
    // The approval (release) strategy does not populate until a cost has been entered.
    if (!isDraft || !form.docType || form.cost === '' || Number(form.cost) <= 0) { setRouting({ loading: false, rows: [] }); return; }
    setRouting((r) => ({ ...r, loading: true }));
    const t = setTimeout(() => nfaService.routingPreview({ docType: form.docType, budget: form.budget, cost: form.cost, ou: user?.ouId, prg: user?.prgId })
      .then((rows) => setRouting({ loading: false, rows })).catch(() => setRouting({ loading: false, rows: [] })), 400);
    return () => clearTimeout(t);
  }, [form.docType, form.budget, form.cost, isDraft, user]);

  // Release strategy ID (NR_CODE), max DoA amount and DoA flag for the creator + selected type and plan.
  useEffect(() => {
    if (!form.docType) { setRoutingInfo(undefined); return undefined; }
    let live = true;
    setRoutingInfo(undefined);
    nfaService.routingInfo({ docType: form.docType, budget: form.budget, documentNo: meta.documentNo || undefined })
      .then((i) => live && setRoutingInfo(i ?? { routingId: null, maxAmount: null, isDoa: false }))
      .catch(() => live && setRoutingInfo({ routingId: null, maxAmount: null, isDoa: false }));
    return () => { live = false; };
  }, [form.docType, form.budget, meta.documentNo]);

  const releaseCode = routingInfo === undefined ? undefined : routingInfo.routingId ?? null;
  const maxDoa = releaseCode != null ? Number(routingInfo.maxAmount ?? 0) : null;
  const costValue = Number(String(form.cost ?? '').replace(/,/g, '')) || 0;
  // DoA-governed type (NDT_DOA_FLAG = 1): a cost above the highest DoA limit blocks both Save Draft and Submit.
  // Custom NFA routes by the creator-chosen approver matrix, so DoA never applies there.
  const costExceedsDoa = !meta.returnFlag && !usingCustom && !!routingInfo?.isDoa && maxDoa !== null && costValue > maxDoa;
  // Strategy for the creator's config is present but NOT mapped to this user (allocated===false, id blanked).
  const notMapped = !usingCustom && routingInfo?.allocated === false;
  const mappingError = routingInfo?.reason ? `${routingInfo.reason} Contact your admin / MDM team.` : `The release strategy is present, however it is not mapped to you for configuration — Operating Unit: ${user?.ouName ?? user?.ouId ?? '—'}, Department: ${user?.deptName ?? user?.prgName ?? user?.prgId ?? '—'}, Type: ${selectedType?.label ?? form.docType ?? '—'}. Contact your admin / MDM team.`;
  const [reqAllocating, setReqAllocating] = useState(false);
  const requestAllocation = async () => {
    setReqAllocating(true);
    try {
      const msg = await nfaService.requestAllocation({ strategyId: Number(releaseCode) || 0, docType: Number(form.docType), budget: Number(form.budget) || 0 });
      toast.success(typeof msg === 'string' ? msg : 'Request sent to the MDM team / administrators.');
    } catch (e) { toast.error(e?.message || 'Could not send the request.'); }
    finally { setReqAllocating(false); }
  };

  // Subject is the proposal text of the document; on this page it is the title (an opened document still carries the old one).
  const payload = () => ({ ...form, subject: form.title, screen: SCREEN, ouId: user?.ouId, prgId: user?.prgId, businessId: user?.businessId });

  const validate = (capexFlag) => {
    const err = validateComposeNfa(form, { docTypeName: selectedType?.label, capexFlag, defaultGainLoss: 1 });
    if (err) { toast.warning(err); return false; }
    return true;
  };

  const onDraft = () => { if (!costExceedsDoa && validate(0)) doc.saveDraft(payload()); };
  const onSubmit = async () => {
    if (costExceedsDoa || !validate(1)) return;
    if (isCustomCategory && !meta.documentNo && !form.customApprovers.length) { toast.error('Please choose the approvers for this Custom NFA before submitting.'); return; }
    if (!isCustomCategory && !meta.documentNo && routing.rows.length === 0 && !form.customApprovers.length) { toast.error(notMapped || routingInfo?.reason ? mappingError : 'Release strategy not present for this NFA type. Please contact the administrator.'); return; }
    if (meta.returnFlag) { setReplyOpen(true); return; }
    await doc.submit(payload());
  };
  const onPrint = () => (meta.documentNo ? setPrintNo(meta.documentNo) : toast.warning('Please check NFA number and try again'));

  // Custom route: show the just-chosen approvers immediately, else the approvers persisted in NFA_FOR_APPROVAL
  // (restored when a saved draft is reopened). Standard route keeps the release-strategy preview for drafts.
  const approvalsRows = isCustomCategory
    ? (customRows.length ? customRows : doc.related.approvals)
    : (isDraft ? routing.rows : doc.related.approvals);
  const canSubmit = !!meta.documentNo && approvalsRows.length > 1 && !costExceedsDoa;
  const approvalsEmpty = isCustomCategory
    ? { emptyTitle: 'No approvers chosen yet', emptyMessage: 'Use the "Choose Approvers" button next to Type; the order you pick becomes the approval sequence.' }
    : !isDraft ? {} : !form.docType
    ? { emptyMessage: 'Select the document type to see the release strategy.' }
    : (form.cost === '' || Number(form.cost) <= 0)
    ? { emptyTitle: 'Enter the proposal cost', emptyMessage: 'The approval strategy populates once the cost is entered.' }
    : releaseCode === null
      ? (notMapped || routingInfo?.reason
        ? { emptyTitle: 'Release strategy not mapped', emptyMessage: mappingError }
        : { emptyTitle: 'Release strategy not present', emptyMessage: 'No release strategy exists for this type and plan. Please contact the administrator.' })
      : costExceedsDoa
        ? { emptyTitle: 'Cost exceeds DoA limit', emptyMessage: `The proposal cost is above the maximum DoA limit (${formatLacs(maxDoa)} Lacs) of this release strategy.` }
        : { emptyTitle: 'No approval level matches', emptyMessage: 'Approvers are selected by DoA limit. Enter the proposal cost; it must be within the limits maintained in the release strategy.' };
  const tabs = [
    { key: 'proposal', label: 'Proposal', icon: 'fa-regular fa-file-lines' },
    { key: 'description', label: 'Description', icon: 'fa-solid fa-align-left' },
    { key: 'gain', label: 'Payback', icon: 'fa-solid fa-scale-balanced' },
    { key: 'clarification', label: 'Clarification', icon: 'fa-regular fa-circle-question', badge: doc.related.returnLog.length },
    { key: 'collaboration', label: 'Collaboration', icon: 'fa-solid fa-handshake-angle', badge: doc.related.collaborations.length },
    { key: 'attachments', label: 'Attachments', icon: 'fa-solid fa-paperclip', badge: doc.files.rows.length },
    { key: 'approvals', label: 'Approvals', icon: 'fa-solid fa-route' },
    { key: 'comm', label: 'Comm', icon: 'fa-solid fa-paper-plane' },
    { key: 'activity', label: 'Log', icon: 'fa-solid fa-clock-rotate-left', badge: activity?.events?.length || undefined },
  ];

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-file-pen" title={cat.label} subtitle={cat.subtitle}

        breadcrumb={isCustomCategory ? [cat.label] : ['General NFA', cat.label]} />
      <LoadingOverlay show={doc.busy === 'load'} text="Loading NFA…" />

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <NfaActionBar meta={meta} busy={doc.busy} locked={locked} canCreate={perms.canCreate !== false} canSubmit={canSubmit} canDraft={!costExceedsDoa} onDraft={onDraft} onSubmit={onSubmit}
            onPrint={onPrint} onNew={doc.reset} onMyNfa={() => setDrawer(true)} />
          {locked && meta.documentNo && <div className="alert alert-info small py-2 mt-3 mb-0"><i className="fa-solid fa-lock me-1" />{doc.lockMessage}</div>}
          {activeReturn && (
            <div className="alert alert-warning py-2 mt-3 mb-0">
              <div className="small fw-semibold mb-1"><i className="fa-solid fa-rotate-left me-1" />Returned by {activeReturn.returnedBy || 'approver'}{activeReturn.returnedTo ? ` to ${activeReturn.returnedTo}` : ''}</div>
              {activeReturn.remark ? <div className="small"><PlainText text={activeReturn.remark} /></div> : null}
            </div>
          )}

          <div className="row g-3 mt-1">
            <div className="col-12 col-sm-6 col-lg-3"><FormField label="NFA ID"><input className="form-control" readOnly value={meta.documentNo} placeholder="Generated on save" /></FormField></div>
            <div className="col-6 col-sm-6 col-lg-2"><FormField label="Date"><input className="form-control" type="date" readOnly value={todayIso()} /></FormField></div>
            <div className="col-6 col-lg-3"><FormField label="Plan" htmlFor="plan"><SelectInput id="plan" value={isCustomCategory ? 2 : form.budget} onChange={set('budget')} options={BUDGET_PLAN} disabled={locked || isCustomCategory || !!meta.returnFlag} placeholder="Select" /></FormField></div>
            <div className="col-6 col-lg-4"><FormField label="Creator"><input className="form-control" readOnly value={(user?.userName || '').toUpperCase()} /></FormField></div>
            <div className="col-12 col-lg-5">
              <FormField label="Type" htmlFor="docType" required>
                <div className="input-group">
                  <SelectInput id="docType" value={form.docType} onChange={set('docType')} options={typeOptions} disabled={locked || !!meta.returnFlag} placeholder={isCustomCategory ? 'Select Custom NFA type' : 'Select document type'} />
                  <button type="button" className={`btn ${isCustomCategory ? 'btn-primary' : 'btn-outline-secondary'}`} title="Choose Custom NFA Approvers" disabled={locked || (!isCustomCategory && !selectedType?.isCustom)} onClick={() => setCustomOpen(true)}>
                    <i className="fa-solid fa-users-gear" />{isCustomCategory && <span className="ms-2 d-none d-sm-inline">Choose Approvers</span>}
                  </button>
                </div>
              </FormField>
              {form.customApprovers.length > 0
                ? <div className="form-text text-success"><i className="fa-solid fa-check me-1" />{form.customApprovers.length} approver(s) chosen — selection order is the approval sequence.</div>
                : isCustomCategory && <div className="form-text text-danger"><i className="fa-solid fa-triangle-exclamation me-1" />Choose the approvers for this Custom NFA; the order you pick is the level of approval.</div>}
            </div>
            <div className="col-6 col-lg-3"><FormField label="Operating Unit"><input className="form-control" readOnly value={user?.ouName || ''} /></FormField></div>
            <div className="col-6 col-lg-4"><FormField label="Department"><input className="form-control" readOnly value={user?.deptName || ''} /></FormField></div>
            <div className="col-6 col-lg-2"><FormField label="Proposal Cost (Lacs)"><input className="form-control" disabled value={form.cost === '' ? '' : formatLacs(costValue)} placeholder="—" /></FormField></div>
            <div className="col-6 col-lg-3"><FormField label="Release Strategy ID">{usingCustom
              ? <div className="d-flex align-items-center gap-2"><input className="form-control flex-shrink-0" readOnly value="CUSTOM" /><span className="form-text text-success text-nowrap">Custom approver route — DoA not applicable</span></div>
              : <div className="d-flex align-items-center gap-2"><input className="form-control flex-shrink-0" readOnly value={releaseCode ?? ''} placeholder="—" />{form.docType && releaseCode === null && (notMapped || routingInfo?.reason ? <span className="form-text text-danger">{mappingError}</span> : <span className="form-text text-danger text-nowrap">Release Strategy Not Maintained, Document can not be submitted</span>)}{costExceedsDoa && <span className="form-text text-danger text-nowrap">Cost exceeds the maximum DoA limit of {formatLacs(maxDoa)} Lacs, document can not be saved or submitted</span>}{routingInfo && !routingInfo.isDoa && releaseCode !== null && <span className="form-text text-success text-nowrap">DoA not applicable for this document type</span>}</div>}</FormField></div>
          </div>
        </div>
      </div>

      <div className="card nfa-card">
        <TabNav tabs={tabs} active={tab} onChange={setTab} />
        <div className="card-body">
          {tab === 'proposal' && (
            <fieldset disabled={locked} className="row g-3">
              <div className="col-12">
                <FormField label="Title" htmlFor="title" required counter={`${form.title.length}/150`} help="Minimum 16 characters.">
                  <input id="title" className="form-control" maxLength={150} placeholder="Proposal Title (max 150 characters)" value={form.title} onChange={(e) => set('title')(e.target.value)} autoComplete="off" />
                </FormField>
              </div>
              <div className="col-12 col-md-4">
                <FormField label="Cost [Lacs (₹)]" htmlFor="cost" required help={isDraft && !meta.returnFlag ? undefined : 'The value cannot be changed after submission.'}>
                  <div className="input-group"><span className="input-group-text">₹</span>
                    <input id="cost" className="form-control" inputMode="decimal" placeholder="Lacs (₹)" value={form.cost} onChange={setNum('cost')} disabled={!isDraft || !!meta.returnFlag} autoComplete="off" />
                    <span className="input-group-text">Lacs</span></div>
                </FormField>
              </div>
              <div className="col-12 col-md-8"><FormField label="Amount in words"><input className="form-control bg-body-tertiary" readOnly value={lakhAmountToWords(form.cost)} placeholder="in Words (₹)" /></FormField></div>
              <div className="col-12"><FormField label="Linked Proposal" htmlFor="link">
                <div className="input-group">
                  <input id="link" className="form-control" value={form.linkedProposal} onChange={(e) => set('linkedProposal')(e.target.value)} placeholder="Reference NFA number (optional) — pick from approved, type your own, or leave blank" autoComplete="off" disabled={locked} />
                  <button type="button" className="btn btn-outline-secondary" title="Select from approved proposals" disabled={locked} onClick={() => setLinkedOpen(true)}><i className="fa-solid fa-list" /></button>
                </div>
              </FormField></div>
              <div className="col-12"><FormField label="Budget Details"><PlainTextArea value={form.budgetDetails} onChange={set('budgetDetails')} placeholder="Budget Details" readOnly={locked} /></FormField></div>
            </fieldset>
          )}

          {tab === 'description' && (
            <div className="accordion nfa-accordion">
              {DESCRIPTION_SECTIONS.map(([k, label, icon]) => (
                <div className="accordion-item" key={k}>
                  <h2 className="accordion-header">
                    <button type="button" className={`accordion-button ${openSection === k ? '' : 'collapsed'}`} onClick={() => setOpenSection(openSection === k ? '' : k)}>
                      <i className={`${icon} me-2 text-primary`} />{label}
                      {form[k] && <i className="fa-solid fa-circle-check text-success ms-2 small" />}
                    </button>
                  </h2>
                  {openSection === k && <div className="accordion-body"><PlainTextArea value={form[k]} onChange={set(k)} placeholder={label} readOnly={locked} /></div>}
                </div>
              ))}
            </div>
          )}

          {tab === 'gain' && (
            <fieldset disabled={locked} className="row g-4">
              <div className="col-12">
                <div className="nfa-subcard nfa-subcard-success">
                  <h6><i className="fa-solid fa-arrow-trend-up me-2" />Gain</h6>
                  <div className="row g-3">
                    <div className="col-12 col-sm-6"><FormField label="Lacs (₹) / Year"><input className="form-control" placeholder="Lacs (₹)" value={form.totalGain} onChange={setNum('totalGain')} /></FormField></div>
                    <div className="col-12 col-sm-6"><FormField label="Gain Type"><SelectInput value={form.gainType} onChange={set('gainType')} options={GAIN_TYPES} placeholder="Select One" /></FormField></div>
                    <div className="col-12 col-sm-6"><FormField label="Term"><SelectInput value={form.gainTerm} onChange={set('gainTerm')} options={TERMS} placeholder="Select One" /></FormField></div>
                    <div className="col-12 col-sm-6"><FormField label="ROI (Month)" required={isRoiCapex}><input className="form-control" placeholder={isRoiCapex ? 'Mandatory Field' : ''} value={form.capexRoiGain} onChange={setNum('capexRoiGain')} /></FormField></div>
                    <div className="col-12 col-sm-6"><FormField label="Clinker (Rs./MT)"><input className="form-control" placeholder="Rs./MT" value={form.clinkerGain} onChange={setNum('clinkerGain')} /></FormField></div>
                    <div className="col-12 col-sm-6"><FormField label="Cement (Rs./MT)"><input className="form-control" placeholder="Rs./MT" value={form.cementGain} onChange={setNum('cementGain')} /></FormField></div>
                  </div>
                </div>
              </div>
            </fieldset>
          )}

          {tab === 'clarification' && <ClarificationTab rows={doc.related.returnLog} loading={doc.related.loading} />}
          {tab === 'collaboration' && <ThreadTable rows={doc.related.collaborations} loading={doc.related.loading} emptyTitle="No collaboration requests" emptyIcon="fa-solid fa-handshake-angle" />}
          {tab === 'attachments' && <AttachmentsPanel documentNo={meta.documentNo} files={doc.files.rows} loading={doc.files.loading} onChanged={doc.reloadFiles} locked={locked} lockMessage={doc.lockMessage} />}
          {tab === 'approvals' && (
            <>
              {!meta.documentNo && <p className="small text-body-secondary"><i className="fa-solid fa-circle-info me-1" />Preview of the release strategy for the selected type, plan and cost.</p>}
              {releaseCode != null && (
                <div className="small mb-2">
                  <span className="badge bg-secondary-subtle text-secondary-emphasis"><i className="fa-solid fa-route me-1" />Release Strategy ID: {releaseCode}</span>
                </div>
              )}
              {notMapped && (
                <div className="small mb-2 text-danger d-flex flex-wrap align-items-center gap-2">
                  <span><i className="fa-solid fa-triangle-exclamation me-1" />{mappingError}</span>
                  <button type="button" className="btn btn-sm btn-outline-primary" title="Email the MDM team / administrators to map this strategy to you"
                    disabled={reqAllocating} onClick={requestAllocation}>
                    <i className={reqAllocating ? 'fa-solid fa-spinner fa-spin' : 'fa-solid fa-envelope'} />
                  </button>
                </div>
              )}
              <ApprovalsTable rows={approvalsRows} loading={routing.loading || doc.related.loading} {...approvalsEmpty}
                onRemind={meta.documentNo && !isDraft ? remind : undefined} remindingId={remindingId} />
            </>
          )}
          {tab === 'comm' && <CommTab documentNo={meta.documentNo} />}
          {tab === 'activity' && <ActivityLogTab documentNo={meta.documentNo} preloaded={activity} />}
        </div>
      </div>

      <MyNfaDrawer show={drawer} onClose={() => setDrawer(false)} documents={doc.myDocs.rows} loading={doc.myDocs.loading}
        canModify={perms.canModify !== false} canDelete={perms.canDelete !== false}
        onView={(d) => { setDrawer(false); doc.open(d, 'view'); }} onEdit={(d) => { setDrawer(false); doc.open(d, 'edit'); }} onDelete={doc.remove} />
      <CustomApproverModal show={customOpen} onClose={() => setCustomOpen(false)} docType={form.docType}
        loadCandidates={() => nfaService.customApproverCandidates({ docType: form.docType, ou: user?.ouId, prg: user?.prgId })}
        onConfirm={async (list, rows) => { await nfaService.saveCustomApprovers(meta.documentNo, list); set('customApprovers')(list); setCustomRows(rows || []); setTab('approval'); toast.success('Custom approval matrix updated.'); }} />
      <ReportPreviewModal documentNo={printNo} onClose={() => setPrintNo(null)} />
      <ReturnReplyModal show={replyOpen} documentNo={meta.documentNo} questionText={openReturnRemark(doc.related.returnLog) || activeReturn?.remark || ''} onClose={() => setReplyOpen(false)}
        onSubmit={async (text, resubmitToId) => { if (await doc.submit(payload(), { replyText: text, resubmitToId })) setReplyOpen(false); }} />
      <LinkedProposalModal show={linkedOpen} ou={user?.ouId} onClose={() => setLinkedOpen(false)}
        onPick={(r) => set('linkedProposal')(r.documentNo)} />
    </div>
  );
}
