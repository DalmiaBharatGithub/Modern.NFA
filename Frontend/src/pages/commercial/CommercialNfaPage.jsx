import { useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import PageHeader from '../../components/common/PageHeader';
import TabNav from '../../components/common/TabNav';
import FormField, { SelectInput } from '../../components/common/FormField';
import MultiSelect from '../../components/common/MultiSelect';
import PlainTextArea from '../../components/common/PlainTextArea';
import { LoadingOverlay } from '../../components/common/Loader';
import NfaActionBar from '../../components/nfa/NfaActionBar';
import MyNfaDrawer from '../../components/nfa/MyNfaDrawer';
import AttachmentsPanel from '../../components/nfa/AttachmentsPanel';
import ApprovalsTable from '../../components/nfa/ApprovalsTable';
import ThreadTable from '../../components/nfa/ThreadTable';
import ClarificationTab, { openReturnRemark } from '../../components/nfa/ClarificationTab';
import CustomApproverModal from '../../components/nfa/CustomApproverModal';
import ReportPreviewModal from '../../components/nfa/ReportPreviewModal';
import ReturnReplyModal from '../../components/nfa/ReturnReplyModal';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { useNfaDocument } from '../../hooks/useNfaDocument';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { lookupService } from '../../services/lookupService';
import { nfaService } from '../../services/nfaService';
import { validateCommercialNfa, sanitizeNumber } from '../../utils/validators';
import { BUDGET_PLAN, DOC_STATUS } from '../../utils/constants';
import { todayIso } from '../../utils/formatters';
import { COMMERCIAL_SCREENS } from './commercialScreens';

const EMPTY = { budget: '1', docType: '', selectedOUs: [], subject: '', cost: '', priceIncrease: '', linkedProposal: '', description: '', customApprovers: [] };

/** Replaces packingBag.aspx, fuelproc.aspx, commercialService.aspx and CommercialRawMaterial.aspx. */
export default function CommercialNfaPage({ screenKey, perms = {} }) {
  const cfg = COMMERCIAL_SCREENS[screenKey];
  useDocumentTitle(cfg.title);
  const { user } = useAuth();
  const toast = useToast();
  const emptyForm = useMemo(() => ({ ...EMPTY, department: cfg.departmentCode }), [cfg.departmentCode]);
  const doc = useNfaDocument({ screen: cfg.formId, emptyForm });
  const { form, setForm, meta, locked } = doc;
  const costFixed = !!meta.returnFlag || (!!meta.documentNo && Number(meta.status) !== DOC_STATUS.DRAFT);   // fixed with the submission
  const [tab, setTab] = useState('proposal');
  const [lk, setLk] = useState({ docTypes: [], ous: [], depts: [] });
  const [drawer, setDrawer] = useState(false);
  const [customOpen, setCustomOpen] = useState(false);
  const [printNo, setPrintNo] = useState(null);
  const [replyOpen, setReplyOpen] = useState(false);
  const [routing, setRouting] = useState({ loading: false, rows: [] });

  useEffect(() => {
    Promise.all([lookupService.documentTypes({ screen: cfg.formId }), lookupService.operatingUnits({ businessId: user?.businessId }), lookupService.departments()])
      .then(([docTypes, ous, depts]) => {
        setLk({ docTypes, ous, depts });
        if (docTypes.length === 1) setForm((f) => (f.docType ? f : { ...f, docType: String(docTypes[0].value) }));
      })
      .catch((e) => toast.error(e));
  }, [cfg.formId, user, toast, setForm]);

  // getOU_BYVAL: OUs eligible for the release strategy of type + plan + department
  useEffect(() => {
    if (!form.docType) return;
    lookupService.operatingUnitsByRule({ docType: form.docType, budget: form.budget, department: cfg.departmentCode })
      .then((ous) => ous.length && setLk((s) => ({ ...s, ous }))).catch(() => {});
  }, [form.docType, form.budget, cfg.departmentCode]);

  useEffect(() => {
    if (meta.documentNo || !form.docType || !form.selectedOUs.length) { if (!meta.documentNo) setRouting({ loading: false, rows: [] }); return; }
    setRouting((r) => ({ ...r, loading: true }));
    nfaService.routingPreview({ docType: form.docType, budget: form.budget, ou: form.selectedOUs.join(','), prg: cfg.departmentCode, screen: cfg.formId })
      .then((rows) => setRouting({ loading: false, rows })).catch(() => setRouting({ loading: false, rows: [] }));
  }, [form.docType, form.budget, form.selectedOUs, meta.documentNo, cfg.departmentCode]);

  // ?doc=…&mode=view|edit from a notification or a dashboard task (runs once per document)
  const [searchParams] = useSearchParams();
  const openedLink = useRef('');
  useEffect(() => {
    const no = searchParams.get('doc');
    if (!no || openedLink.current === no) return;
    openedLink.current = no;
    doc.open({ documentNo: no }, searchParams.get('mode') === 'edit' ? 'edit' : 'view');
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [searchParams]);

  const set = (k) => (v) => setForm((f) => ({ ...f, [k]: v }));
  const selectedType = lk.docTypes.find((t) => String(t.value) === String(form.docType));
  const payload = () => ({ ...form, department: cfg.departmentCode, screen: cfg.formId, businessId: user?.businessId });
  const check = (flag) => { const e = validateCommercialNfa({ ...form, documentNo: meta.documentNo }, flag); if (e) { toast.warning(e); return false; } return true; };

  const onDraft = () => { if (check(0)) doc.saveDraft(payload()); };
  const onSubmit = () => {
    if (!check(1)) return;
    if (meta.returnFlag) { setReplyOpen(true); return; }
    doc.submit(payload(), { requireDraft: true });
  };

  const tabs = [
    { key: 'proposal', label: 'Proposal', icon: 'fa-regular fa-file-lines' },
    { key: 'clarification', label: 'Clarification', icon: 'fa-regular fa-circle-question', badge: doc.related.returnLog.length },
    { key: 'collaboration', label: 'Collaboration', icon: 'fa-solid fa-handshake-angle', badge: doc.related.collaborations.length },
    { key: 'attachments', label: 'Attachments', icon: 'fa-solid fa-paperclip', badge: doc.files.rows.length },
    { key: 'approvals', label: 'Approvals', icon: 'fa-solid fa-route' },
  ];

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon={cfg.icon} title={cfg.title} subtitle={cfg.subtitle} breadcrumb={['Commercial', cfg.title]} />
      <LoadingOverlay show={doc.busy === 'load'} text="Loading NFA…" />

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <NfaActionBar meta={meta} busy={doc.busy} locked={locked} canCreate={perms.canCreate !== false} onDraft={onDraft} onSubmit={onSubmit}
            onPrint={() => (meta.documentNo ? setPrintNo(meta.documentNo) : toast.warning('Please check NFA number and try again'))}
            onNew={doc.reset} onMyNfa={() => setDrawer(true)} />
          {!meta.documentNo && <div className="small text-body-secondary mt-2"><i className="fa-solid fa-circle-info me-1" />Save as draft first to generate the NFA number, then submit.</div>}
          {locked && meta.documentNo && <div className="alert alert-info small py-2 mt-3 mb-0"><i className="fa-solid fa-lock me-1" />{doc.lockMessage}</div>}

          <div className="row g-3 mt-1">
            <div className="col-12 col-sm-6 col-lg-3"><FormField label="NFA ID"><input className="form-control" readOnly value={meta.documentNo} placeholder="Generated on save" /></FormField></div>
            <div className="col-6 col-lg-2"><FormField label="Date"><input className="form-control" type="date" readOnly value={todayIso()} /></FormField></div>
            {/* Legacy: cmbPlan is disabled and fixed to "Budgeted" for commercial screens */}
            <div className="col-6 col-lg-2"><FormField label="Plan"><SelectInput value={form.budget} onChange={set('budget')} options={BUDGET_PLAN} disabled /></FormField></div>
            <div className="col-12 col-sm-6 col-lg-5"><FormField label="Creator"><input className="form-control" readOnly value={(user?.userName || '').toUpperCase()} /></FormField></div>
            <div className="col-12 col-lg-4">
              <FormField label="Type" htmlFor="ctype" required>
                <div className="input-group">
                  <SelectInput id="ctype" value={form.docType} onChange={set('docType')} options={lk.docTypes} disabled={locked} placeholder="Select document type" />
                  <button type="button" className="btn btn-outline-secondary" title="Custom NFA Approvers" disabled={locked || !selectedType?.isCustom} onClick={() => setCustomOpen(true)}><i className="fa-solid fa-users-gear" /></button>
                </div>
              </FormField>
            </div>
            <div className="col-12 col-md-6 col-lg-4">
              <FormField label="Operating Units" required htmlFor="ous">
                <MultiSelect id="ous" options={lk.ous} value={form.selectedOUs} onChange={set('selectedOUs')} placeholder="Select Operating Units" disabled={locked} />
              </FormField>
            </div>
            <div className="col-12 col-md-6 col-lg-4">
              <FormField label="Department"><MultiSelect options={lk.depts} value={[cfg.departmentCode]} onChange={() => {}} disabled placeholder="Select Department" /></FormField>
            </div>
          </div>
        </div>
      </div>

      <div className="card nfa-card">
        <TabNav tabs={tabs} active={tab} onChange={setTab} />
        <div className="card-body">
          {tab === 'proposal' && (
            <fieldset disabled={locked} className="row g-3">
              <div className="col-12">
                <FormField label="Subject" htmlFor="subject" required counter={`${form.subject.length}/150`} help="Minimum 16 characters.">
                  <input id="subject" className="form-control" maxLength={150} placeholder="Proposal Subject (max 150 characters)" value={form.subject} onChange={(e) => set('subject')(e.target.value)} autoComplete="off" />
                </FormField>
              </div>
              <div className="col-12 col-md-4">
                <FormField label="Cost [Lacs (₹)]" required htmlFor="ccost" help={costFixed ? 'The value cannot be changed after submission.' : undefined}>
                  <div className="input-group"><span className="input-group-text">₹</span><input id="ccost" className="form-control" inputMode="decimal" placeholder="Lacs (₹)" value={form.cost} disabled={costFixed} onChange={(e) => set('cost')(sanitizeNumber(e.target.value))} /><span className="input-group-text">Lacs</span></div>
                </FormField>
              </div>
              <div className="col-12 col-md-4">
                <FormField label="Price Increase [%]" htmlFor="pinc">
                  <div className="input-group"><input id="pinc" className="form-control" inputMode="decimal" placeholder="Percentage (%)" value={form.priceIncrease} onChange={(e) => set('priceIncrease')(sanitizeNumber(e.target.value))} /><span className="input-group-text">%</span></div>
                </FormField>
              </div>
              <div className="col-12 col-md-4"><FormField label="Linked Proposal" htmlFor="clink"><input id="clink" className="form-control" value={form.linkedProposal} onChange={(e) => set('linkedProposal')(e.target.value)} placeholder="Reference NFA (optional)" autoComplete="off" /></FormField></div>
              <div className="col-12">
                <FormField label="Description" required>
                  <PlainTextArea value={form.description} onChange={set('description')} readOnly={locked} maxLength={cfg.descriptionMax || undefined} minHeight={180}
                    placeholder={cfg.descriptionMax ? `Description of approvals (${cfg.descriptionMax} characters max)` : 'Description of approvals'} />
                </FormField>
              </div>
            </fieldset>
          )}
          {tab === 'clarification' && <ClarificationTab rows={doc.related.returnLog} loading={doc.related.loading} />}
          {tab === 'collaboration' && <ThreadTable rows={doc.related.collaborations} loading={doc.related.loading} emptyTitle="No collaboration requests" emptyIcon="fa-solid fa-handshake-angle" />}
          {tab === 'attachments' && <AttachmentsPanel documentNo={meta.documentNo} files={doc.files.rows} loading={doc.files.loading} onChanged={doc.reloadFiles} locked={locked} lockMessage={doc.lockMessage} />}
          {tab === 'approvals' && <ApprovalsTable rows={meta.documentNo ? doc.related.approvals : routing.rows} loading={routing.loading || doc.related.loading} showDoa={false} />}
        </div>
      </div>

      <MyNfaDrawer show={drawer} onClose={() => setDrawer(false)} documents={doc.myDocs.rows} loading={doc.myDocs.loading}
        canModify={perms.canModify !== false} canDelete={perms.canDelete !== false}
        onView={(d) => { setDrawer(false); doc.open(d, 'view'); }} onEdit={(d) => { setDrawer(false); doc.open(d, 'edit'); }} onDelete={doc.remove} />
      <CustomApproverModal show={customOpen} onClose={() => setCustomOpen(false)} docType={form.docType}
        loadCandidates={() => nfaService.customApproverCandidates({ docType: form.docType })}
        onConfirm={async (list) => { await nfaService.saveCustomApprovers(meta.documentNo, list); set('customApprovers')(list); toast.success('Custom approval matrix updated.'); }} />
      <ReportPreviewModal documentNo={printNo} onClose={() => setPrintNo(null)} />
      <ReturnReplyModal show={replyOpen} documentNo={meta.documentNo} questionText={openReturnRemark(doc.related.returnLog)} onClose={() => setReplyOpen(false)}
        onSubmit={async (text, resubmitToId) => { if (await doc.submit(payload(), { requireDraft: true, replyText: text, resubmitToId })) setReplyOpen(false); }} />
    </div>
  );
}
