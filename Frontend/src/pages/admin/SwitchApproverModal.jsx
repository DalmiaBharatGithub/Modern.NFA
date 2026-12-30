import { useEffect, useMemo, useRef, useState } from 'react';
import Modal from '../../components/common/Modal';
import TabNav from '../../components/common/TabNav';
import MultiSelect from '../../components/common/MultiSelect';
import { EMPTY_SWITCH_FILTER, applySwitchFilter, filterOptions } from './routing/switchFilters';
import SwitchPersonList, { switchPeople } from './routing/SwitchPersonList';
import SwitchNfaApprover from './routing/SwitchNfaApprover';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { routingService } from '../../services/routingService';
import { sanitizeNumber, validateRestructure } from '../../utils/validators';
import { formatLacs, formatDate } from '../../utils/formatters';

const ACTIVITIES = [
  { value: 1, label: 'Swap Approver' }, { value: 2, label: 'Add Approver (After)' },
  { value: 3, label: 'Add Approver (Before)' }, { value: 4, label: 'Remove Approver' },
];
// Label and list of the two people per activity. present: people of the release strategies; otherwise active approvers.
const PEOPLE = {
  1: [{ key: 'presentId', label: 'Present Approver', present: true }, { key: 'otherId', label: 'New Approver' }],
  2: [{ key: 'presentId', label: 'Approver to be added' }, { key: 'otherId', label: 'Preceding Approver (add after)', present: true }],
  3: [{ key: 'presentId', label: 'Approver to be added' }, { key: 'otherId', label: 'Succeeding Approver (add before)', present: true }],
  4: [{ key: 'presentId', label: 'Approver to be removed', present: true }],
};
const EMPTY = { activity: '', ouId: '', presentId: '', otherId: '' };
const routingKey = (r) => `${r.routingId}:${r.level}`;
const documentKey = (r) => `${r.nfaId}:${r.documentNo}`;

/** Table with a tick box per row and a select-all box in the header (single, multiple or all rows). */
function SelectTable({ rows, keyOf, selected, onChange, columns, emptyText, viewOnly = false, blocked = () => '' }) {
  const allRef = useRef(null);
  const free = rows.filter((r) => !blocked(r));
  const all = free.length > 0 && free.every((r) => selected.has(keyOf(r)));
  const some = rows.some((r) => selected.has(keyOf(r)));
  useEffect(() => { if (allRef.current) allRef.current.indeterminate = some && !all; }, [some, all]);

  const toggle = (k) => onChange((prev) => { const n = new Set(prev); if (n.has(k)) n.delete(k); else n.add(k); return n; });
  // Rows that a filter hides keep their tick; only the shown rows are saved.
  const toggleAll = () => onChange((prev) => { const n = new Set(prev); free.forEach((r) => { if (all) n.delete(keyOf(r)); else n.add(keyOf(r)); }); return n; });

  if (!rows.length) return <div className="text-muted small p-3">{emptyText}</div>;
  return (
    <div className="table-responsive" style={{ maxHeight: 'max(240px, calc(100vh - 430px))', overflowY: 'auto' }}>
      <table className="table table-sm nfa-table align-middle mb-0">
        <thead>
          <tr>
            {!viewOnly && <th scope="col" style={{ width: 36 }}>
              <input ref={allRef} type="checkbox" className="form-check-input" checked={all} disabled={!free.length} onChange={toggleAll} aria-label="Select all rows" />
            </th>}
            {columns.map((c) => <th key={c.key} scope="col" className={c.className}>{c.header}</th>)}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const k = keyOf(r);
            return (
              <tr key={k} className={!viewOnly && selected.has(k) ? 'table-active' : undefined}>
                {!viewOnly && <td><input type="checkbox" className="form-check-input" checked={!blocked(r) && selected.has(k)} disabled={!!blocked(r)} title={blocked(r) || undefined} onChange={() => toggle(k)} aria-label="Select row" /></td>}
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
  { key: 'prGroup', header: 'Department', render: (r) => `${r.prgCode} – ${r.prGroup}` },
  { key: 'line', header: 'Line', render: (r) => r.line || '–' },
  { key: 'docTypeName', header: 'Document Type' },
  { key: 'budgetName', header: 'Plan' },
  { key: 'level', header: 'Level', render: (r) => <span className="nfa-level">L-{String(r.level).padStart(2, '0')}</span> },
  { key: 'amount', header: 'Amount (Lacs)', className: 'text-end', render: (r) => formatLacs(r.amount) },
  { key: 'routingId', header: 'Routing ID' },
];
const DOCUMENT_COLUMNS = [
  { key: 'documentNo', header: 'Document No.' },
  { key: 'ou', header: 'OU' },
  { key: 'prGroup', header: 'Department' },
  { key: 'docTypeName', header: 'Document Type' },
  { key: 'budgetName', header: 'Plan' },
  { key: 'level', header: 'Level', render: (r) => <span className="nfa-level">L-{String(r.level).padStart(2, '0')}</span> },
  { key: 'receivedOn', header: 'Received', render: (r) => (r.receivedOn ? formatDate(r.receivedOn) : '–') },
  { key: 'status', header: 'Status', render: (r) => <span className={`nfa-status ${r.pending ? 'nfa-status-warning' : 'nfa-status-info'}`}>{r.pending ? 'Pending with the approver' : 'Not reached yet'}</span> },
];

/**
 * Switch approver in release strategies (swap / add after / add before / remove), or of one running NFA (tab In one NFA).
 * Tab Activity: what to do, and the people from list boxes. Tab Search Result: filters in one line, then release strategies and approval documents; the ticked rows that are shown are saved.
 * Release strategies are ticked at first, approval documents never.
 * Approvers of created NFAs are changed by an administrator only; other users see them. The API checks both, and the operating units.
 */
export default function SwitchApproverModal({ show, onClose, onApplied }) {
  const toast = useToast();
  const confirm = useConfirm();
  const [form, setForm] = useState(EMPTY);
  const [preview, setPreview] = useState(null);
  const [selRoutings, setSelRoutings] = useState(new Set());
  const [selDocs, setSelDocs] = useState(new Set());
  const [busy, setBusy] = useState(null);
  const [options, setOptions] = useState(null);   // { administrator, ous, departments, lines, docTypes, plans }
  const [filter, setFilter] = useState(EMPTY_SWITCH_FILTER);
  const [tab, setTab] = useState('strategies');
  const [doa, setDoa] = useState('');
  const [step, setStep] = useState('activity');    // 'activity' | 'result' | 'nfa'
  const [people, setPeople] = useState([]);

  useEffect(() => {
    if (show) { setForm(EMPTY); setPreview(null); setSelRoutings(new Set()); setSelDocs(new Set()); setBusy(null); setFilter(EMPTY_SWITCH_FILTER); setTab('strategies'); setDoa(''); setStep('activity');
      routingService.switchOptions().then((o) => { setOptions(o); if (o.ous.length === 1) setForm((f) => ({ ...f, ouId: String(o.ous[0].value) })); }).catch((e) => toast.error(e));
      routingService.switchApprovers().then(setPeople).catch((e) => toast.error(e)); }
  }, [show, toast]);

  const change = (patch) => { setForm((f) => ({ ...f, ...patch })); setPreview(null); setSelRoutings(new Set()); setSelDocs(new Set()); };
  const act = Number(form.activity);
  const ou = Number(form.ouId) || 0;
  const label = ACTIVITIES.find((a) => a.value === act)?.label;
  const admin = options?.administrator === true;
  const lists = useMemo(() => filterOptions(options), [options]);
  const routings = useMemo(() => applySwitchFilter(preview?.routings || [], filter, lists), [preview, filter, lists]);
  const documents = useMemo(() => applySwitchFilter(preview?.documents || [], filter, lists, true), [preview, filter, lists]);
  // Swap and add: the new person must be an approver of the unit of the strategy, or a universal approver.
  const newcomer = people.find((p) => String(p.value) === String(act === 1 ? form.otherId : act === 4 ? '' : form.presentId));
  const blocked = (r) => (newcomer && newcomer.kind !== 'Universal approver' && newcomer.ouId !== r.ouId ? `${newcomer.name} is not an approver of ${r.ou}` : '');
  const pickedRoutings = routings.filter((r) => selRoutings.has(routingKey(r)) && !blocked(r));
  const blockedCount = routings.filter(blocked).length;
  const pickedDocs = admin && act !== 4 ? documents.filter((d) => selDocs.has(documentKey(d))) : [];
  const askDoa = (act === 2 || act === 3) && pickedRoutings.some((r) => r.isDoa);
  const filterBox = (key, title) => (
    <FormField label={title} htmlFor={`sw-f-${key}`} key={key}>
      <MultiSelect id={`sw-f-${key}`} options={lists[key]} value={filter[key] ?? lists[key].map((o) => o.value)} maxChips={1} allText="All" placeholder="Nothing checked"
        checkAllText="Check all" clearText="Uncheck all (reset)" onChange={(v) => setFilter((f) => ({ ...f, [key]: v.length === lists[key].length ? null : v }))} />
    </FormField>
  );

  const search = async () => {
    const err = validateRestructure(form);
    if (err) { toast.warning(err); return; }
    setBusy('search');
    try {
      const res = await routingService.restructurePreview(form);
      setPreview(res);
      setSelRoutings(new Set(res.routings.map(routingKey)));
      setSelDocs(new Set());   // approval documents are chosen one by one or with the box in the header
      setFilter({ ...EMPTY_SWITCH_FILTER, ous: ou && lists.ous.length > 1 ? [ou] : null });
      setStep('result');
      setTab(res.routings.length || !res.documents.length ? 'strategies' : 'documents');
      if (!res.routings.length && !res.documents.length) toast.info('No release strategy or approval document found for this approver.');
    } catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  const nothingSelected = pickedRoutings.length === 0 && pickedDocs.length === 0;

  const apply = async () => {
    if (nothingSelected) { toast.warning('Please select at least one row and try again.'); return; }
    const ok = await confirm({
      title: label,
      message: `${label}: ${pickedRoutings.length} release strategy level(s)${act === 4 || !admin ? '' : ` and ${pickedDocs.length} approval document(s)`} will be updated.${askDoa ? ` DoA limit of the new approver: ${doa.trim() || '0'} Lacs.` : ''} Continue?`,
      confirmText: 'Continue', tone: 'primary',
    });
    if (!ok) return;
    setBusy('apply');
    try {
      const msg = await routingService.restructureApply(
        form, pickedRoutings, pickedDocs, askDoa ? Number(doa || 0) : 0,
      );
      toast.success(msg || 'All routing successfully restructured');
      onApplied?.();
      onClose();
    } catch (e) { toast.error(e); setBusy(null); }
  };

  return (
    <Modal show={show} onClose={onClose} size="xl" tall icon="fa-solid fa-right-left" title="Switch Approver" staticBackdrop
      footer={<>
        <button className="btn btn-light" onClick={onClose}>Close</button>
        {step === 'activity' && <LoadingButton loading={busy === 'search'} icon="fa fa-search" onClick={search} disabled={!act}>Search</LoadingButton>}
        {step === 'result' && <LoadingButton loading={busy === 'apply'} icon="fa-solid fa-check" onClick={apply} disabled={!preview || nothingSelected}>
          {act === 4 ? 'Remove' : 'Save'}
        </LoadingButton>}
      </>}>
      <TabNav active={step} onChange={(k) => { if (k === 'result' && !preview) { search(); return; } setStep(k); }}
        tabs={[{ key: 'activity', label: 'Activity', icon: 'fa-solid fa-user-pen' }, { key: 'result', label: 'Search Result', icon: 'fa-solid fa-list-check' }, { key: 'nfa', label: 'In one NFA', icon: 'fa-solid fa-file-lines' }]} />
      {step === 'nfa' && <SwitchNfaApprover viewOnly={!!options && !admin} />}

      {step === 'activity' && (
        <div className="row g-3 pt-3">
          <div className="col-12 col-md-6"><FormField label="Activity" required htmlFor="sw-act">
            <SelectInput id="sw-act" value={form.activity} onChange={(v) => change({ activity: v, presentId: '', otherId: '' })} options={ACTIVITIES} placeholder="Select" /></FormField></div>
          <div className="col-12 col-md-6"><FormField label="OU" htmlFor="sw-ou" help="The lists show the people of this OU and the universal approvers">
            <SelectInput id="sw-ou" value={form.ouId} onChange={(v) => change({ ouId: v, presentId: '', otherId: '' })} options={options?.ous || []} placeholder={options && !options.administrator ? 'All my OUs' : 'All OUs'} /></FormField></div>
          {(PEOPLE[act] || []).map((p) => (
            <div className="col-12 col-md-6" key={`${act}-${p.key}`}>
              <SwitchPersonList id={`sw-${p.key}`} label={p.label} people={switchPeople(people, ou, p.present)} value={form[p.key]} onChange={(v) => change({ [p.key]: v })}
                help={p.present ? 'People in active release strategies, or with a pending NFA' : 'OU approvers, unit approvers and universal approvers'} />
            </div>
          ))}
          {!act && <p className="small text-body-secondary mb-0">Select an activity. The lists of approvers appear here.</p>}
        </div>
      )}

      {step === 'result' && preview && (
        <div className="pt-3">
          <div className="d-flex flex-wrap gap-2 align-items-center mb-2">
            <strong className="me-auto"><i className="fa-solid fa-filter me-1" />Filters</strong>
            <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setFilter(EMPTY_SWITCH_FILTER)}>Check all filters</button>
            <button type="button" className="btn btn-sm btn-outline-secondary" onClick={() => setFilter(Object.fromEntries(Object.keys(EMPTY_SWITCH_FILTER).map((k) => [k, []])))}>Uncheck all (reset)</button>
          </div>
          <div className="nfa-switch-filters mb-3">{filterBox('ous', 'OU')}{filterBox('departments', 'Department')}{filterBox('lines', 'Line')}{filterBox('docTypes', 'Document Type')}{filterBox('plans', 'Plan')}{filterBox('statuses', 'Status (documents)')}</div>
          <div className="small text-muted mb-2"><i className="fa-solid fa-user-check me-1" />{label}: data of <strong>{preview.approverName}</strong>
            {act === 2 || act === 3 ? ' (reference approver)' : ''}{newcomer ? <>, new approver <strong>{newcomer.name}</strong></> : null}</div>

          <TabNav active={tab} onChange={setTab} tabs={[{ key: 'strategies', label: `Release Strategy (${pickedRoutings.length} of ${routings.length})`, icon: 'fa-solid fa-route' },
            { key: 'documents', label: admin && act !== 4 ? `Approval Document (${pickedDocs.length} of ${documents.length})` : `Approval Document (${documents.length})`, icon: 'fa-solid fa-file-lines' }]} />
          {tab === 'strategies' && blockedCount > 0 && <div className="alert alert-info small py-2 my-2"><i className="fa-solid fa-circle-info me-1" />{blockedCount} row(s) cannot be checked, because {newcomer.name} is neither an approver of that OU nor a universal approver.</div>}
          {tab === 'strategies' && <SelectTable rows={routings} keyOf={routingKey} selected={selRoutings} onChange={setSelRoutings} blocked={blocked}
            columns={ROUTING_COLUMNS} emptyText={preview.routings.length ? 'No release strategy matches the filters.' : 'This approver is not part of any active release strategy.'} />}
          {tab === 'documents' && <>
            {!admin && <div className="alert alert-info small py-2 mb-2"><i className="fa-solid fa-eye me-1" />View only: the approvers of a created NFA are changed by an administrator.</div>}
            <SelectTable rows={documents} keyOf={documentKey} selected={selDocs} onChange={setSelDocs} viewOnly={!admin || act === 4}
              columns={DOCUMENT_COLUMNS} emptyText={preview.documents.length ? 'No document matches the filters.' : 'No documents found.'} />
          </>}
          {askDoa && (
            <div className="row g-2 mt-1"><div className="col-12 col-sm-6 col-lg-4"><FormField label="DoA Limit of the new approver (Rs. Lacs)" htmlFor="sw-doa" help="For document types with DoA. Empty = 0.">
              <input id="sw-doa" className="form-control" inputMode="decimal" autoComplete="off" placeholder="0" value={doa} onChange={(e) => setDoa(sanitizeNumber(e.target.value))} />
            </FormField></div></div>
          )}

          {act === 4 && <div className="alert alert-warning small mt-3 mb-0"><i className="fa-solid fa-triangle-exclamation me-1" />The approver is removed from the selected release strategy levels.{preview.documents.length > 0 && ` ${preview.documents.length} NFA(s) that exist already stay with this approver. Use Swap Approver or In one NFA to give them to somebody else.`}</div>}
          {act === 1 && <div className="alert alert-warning small mt-3 mb-0"><i className="fa-solid fa-triangle-exclamation me-1" />The selected {admin ? 'release strategy levels and approval documents' : 'release strategy levels'} are moved to the new approver. The DoA limit of a level stays as it is.</div>}
          {(act === 2 || act === 3) && <div className="alert alert-warning small mt-3 mb-0"><i className="fa-solid fa-triangle-exclamation me-1" />The approver is added {act === 2 ? 'after' : 'before'} the reference approver in the selected {admin ? 'release strategy levels and approval documents' : 'release strategy levels'}.</div>}
        </div>
      )}
    </Modal>
  );
}
