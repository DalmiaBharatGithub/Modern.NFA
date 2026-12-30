import { useEffect, useMemo, useState } from 'react';
import PageHeader from '../../components/common/PageHeader';
import DataTable from '../../components/common/DataTable';
import FormField, { SelectInput } from '../../components/common/FormField';
import LoadingButton from '../../components/common/LoadingButton';
import { useToast } from '../../context/ToastContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { routingService } from '../../services/routingService';
import { userMasterService } from '../../services/userMasterService';
import { lookupService } from '../../services/lookupService';
import { validateRoutingHeader, validateRoutingLevel, validateRoutingSearch, sanitizeNumber } from '../../utils/validators';
import { formatLacs } from '../../utils/formatters';
import { downloadRoutingTemplate } from '../../utils/excel';
import SwitchApproverModal from './SwitchApproverModal';
import RoutingLogsModal from './routing/RoutingLogsModal';
import CopyStrategyModal from './routing/CopyStrategyModal';
import RoutingUploadModal from './routing/RoutingUploadModal';
import ApproverPickModal from './routing/ApproverPickModal';

/** Green dot = active approver, red dot = inactive (Outlook-style). */
function StatusDot({ active }) {
  return <span className={`nfa-dot ${active ? 'nfa-dot-on' : 'nfa-dot-off'}`} title={active ? 'Active approver' : 'Inactive approver'}
    style={{ display: 'inline-block', width: 10, height: 10, borderRadius: '50%', background: active ? '#1a9e4b' : '#d4333f', boxShadow: `0 0 0 2px ${active ? 'rgba(26,158,75,.2)' : 'rgba(212,51,63,.2)'}` }} />;
}

const EMPTY_HEADER = { businessId: '', ouId: '', prgId: '', docType: '', budget: '', lineId: '' };

/**
 * Replaces routing.aspx (+ JS/js_Routing.js) – release strategy (approval matrix) maintenance.
 * Search needs only Business + OU and lists every strategy of the OU (other fields narrow the list); the list can be downloaded
 * in the upload template format (with Routing ID), edited and uploaded again. Open a strategy from the list to edit, copy or see its logs.
 * Combination: business, OU, department, document type, line, budget. Approvers: OU / unit approvers of the OU and universal approvers,
 * each only once per strategy. A saved strategy is edited in place (same routing ID), copied to a new combination, or checked in
 * Routing Logs (Present vs Logs). Strategies can also be uploaded from the Excel template.
 */
export default function RoutingPage({ perms = {} }) {
  useDocumentTitle('Release Strategy');
  const toast = useToast();
  const confirm = useConfirm();
  const [lk, setLk] = useState({ businesses: [], ous: [], depts: [], docTypes: [], budgets: [], approvers: [], lines: [] });
  const [h, setH] = useState(EMPTY_HEADER);
  const [amount, setAmount] = useState('');
  const [approverId, setApproverId] = useState('');
  const [levels, setLevels] = useState([]);
  const [original, setOriginal] = useState([]);  // saved levels (cancel edit)
  const [routingId, setRoutingId] = useState('');
  const [saved, setSaved] = useState(false);     // loaded from DB or just saved
  const [editing, setEditing] = useState(false); // editing the levels of a saved strategy
  const [busy, setBusy] = useState(null);
  const [modal, setModal] = useState(null);      // 'swap' | 'logs' | 'copy' | 'upload'
  const [picker, setPicker] = useState(null);    // { mode: 'change'|'insert', index } for the approver list (edit mode)
  const [results, setResults] = useState(null);  // search list rows (one per level) or null before the first search
  const [listFilter, setListFilter] = useState(null);
  const [idText, setIdText] = useState('');      // Routing ID box: search by ID
  const [defaultBusiness, setDefaultBusiness] = useState('');
  const [options, setOptions] = useState(null);  // document types with DoA, administrator yes / no

  useEffect(() => {
    Promise.all([userMasterService.businesses(), lookupService.departments(), lookupService.allDocumentTypes(), routingService.budgetTypes()])
      .then(([businesses, depts, docTypes, budgets]) => {
        setLk((s) => ({ ...s, businesses, depts, docTypes, budgets }));
        const cement = String(businesses.find((b) => b.label.trim().toLowerCase() === 'cement')?.value ?? '');
        setDefaultBusiness(cement); setH((x) => (x.businessId ? x : { ...x, businessId: cement }));
      })
      .catch((e) => toast.error(e));
    routingService.switchOptions().then(setOptions).catch(() => {});
  }, [toast]);

  // Cascades: business -> OU; OU -> lines and approvers (OU / unit approvers of the OU + universal approvers)
  useEffect(() => {
    if (!h.businessId) { setLk((s) => ({ ...s, ous: [] })); return; }
    lookupService.operatingUnits({ businessId: h.businessId }).then((ous) => setLk((s) => ({ ...s, ous }))).catch(() => {});
  }, [h.businessId]);
  useEffect(() => {
    if (!h.ouId) { setLk((s) => ({ ...s, approvers: [], lines: [] })); return; }
    userMasterService.lines(Number(h.ouId)).then((lines) => setLk((s) => ({ ...s, lines }))).catch(() => {});
    routingService.approvers({ businessId: h.businessId, ouId: h.ouId, prgId: h.prgId || 0, docType: h.docType || 0 })
      .then((approvers) => setLk((s) => ({ ...s, approvers }))).catch(() => {});
  }, [h.businessId, h.ouId, h.prgId, h.docType]);

  const canAddLevels = !saved || editing;
  const canEdit = perms.canModify !== false;
  const dirty = editing || (!saved && levels.length > 0);
  const isDoa = options?.docTypes.some((d) => String(d.value) === String(h.docType) && d.isDoa) === true;
  const closeStrategy = () => { setLevels([]); setOriginal([]); setRoutingId(''); setIdText(''); setSaved(false); setEditing(false); setAmount(''); setApproverId(''); };
  /** true = nothing unsaved, or the user agrees to lose it. */
  const mayLeave = async () => !dirty || confirm({ title: 'Unsaved changes', message: 'The approval levels on the screen are not saved. Continue without saving?', confirmText: 'Continue' });
  // The selection can always be changed; the strategy on the screen belongs to the old selection and is closed.
  const setHeader = (k) => async (v) => {
    if (!(await mayLeave())) return;
    if (levels.length || saved) closeStrategy();
    setIdText('');
    setH((x) => ({ ...x, [k]: v, ...(k === 'businessId' ? { ouId: '', lineId: '' } : {}), ...(k === 'ouId' ? { lineId: '' } : {}) }));
  };
  const label = (arr, v) => arr.find((o) => String(o.value) === String(v))?.label || '';
  // active lines, plus the strategy's own line when it has been disabled since
  const lineOptions = lk.lines.filter((l) => Number(l.active) === 1 || String(l.value) === String(h.lineId))
    .map((l) => ({ value: l.value, label: Number(l.active) === 1 ? l.label : `${l.label} (inactive)` }));
  // 4.3 – an approver can be selected only once per strategy
  const approverOptions = useMemo(() => lk.approvers.filter((a) => !levels.some((l) => String(l.approverId) === String(a.value))), [lk.approvers, levels]);

  const showSaved = (res) => {
    const ls = res.levels.map((l) => ({ ...l }));
    setLevels(ls); setOriginal(ls); setEditing(false);
    setRoutingId(res.routingId); setIdText(String(res.routingId)); setSaved(true);
    if (res.lineId) setH((x) => ({ ...x, lineId: res.lineId }));
  };

  // one entry per strategy for the results grid
  const strategies = useMemo(() => {
    const map = new Map();
    (results || []).forEach((r) => {
      if (!map.has(r.routingId)) map.set(r.routingId, { ...r, levels: [] });
      map.get(r.routingId).levels.push(r);
    });
    return [...map.values()].map((x) => ({ ...x, levels: x.levels.sort((a, b) => a.level - b.level) }));
  }, [results]);

  const runList = async (filter, { quiet = false } = {}) => {
    const rows = await routingService.list(filter);
    setResults(rows); setListFilter(filter);
    if (!quiet) {
      const n = new Set(rows.map((r) => r.routingId)).size;
      if (n) toast.success(`${n} release strateg${n === 1 ? 'y' : 'ies'} found.`); else toast.info(filter.routingId ? `No active release strategy has the Routing ID ${filter.routingId}.` : 'No release strategy found for the selected filters.');
    }
    return rows;
  };

  /** Search: by Routing ID alone, or Business + OU mandatory; department, document type, line and plan narrow the list when chosen. */
  const search = async () => {
    const id = Number(idText) || 0;
    const err = validateRoutingSearch(h, id);
    if (err) { toast.warning(err); return; }
    if (!(await mayLeave())) return;
    if (dirty) closeStrategy();
    setBusy('search');
    try {
      const rows = await runList(id ? { routingId: id } : { ...h });
      if (id && rows.length) openStrategy({ ...rows[0], levels: [...rows].sort((a, b) => a.level - b.level) });
    } catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  /** Load one strategy of the list into the form (edit levels, copy, routing logs, delete). */
  const openStrategy = (st) => {
    setH({ businessId: String(st.businessId), ouId: String(st.ouId), prgId: String(st.prgId), docType: String(st.docType), budget: String(st.budget), lineId: st.lineId ? String(st.lineId) : '' });
    showSaved({ routingId: st.routingId, lineId: st.lineId, levels: st.levels.map((l) => ({
      level: l.level, approverId: l.approverId, approver: l.approver, approverActive: l.approverActive !== false, amount: l.amount, business: l.business, ou: l.ou,
      prGroup: l.prGroup, docTypeName: l.docTypeName, budgetName: l.budgetName })) });
    setAmount(''); setApproverId('');
    window.scrollTo?.({ top: 0, behavior: 'smooth' });
  };

  const refreshList = async () => { if (listFilter) { try { await runList(listFilter, { quiet: true }); } catch { /* keep the old list */ } } };

  const downloadList = async () => {
    if (!results?.length) return;
    setBusy('download');
    try {
      const name = `Release_Strategy_${(results[0].ou || 'OU').replace(/[^A-Za-z0-9]+/g, '_')}`;
      await downloadRoutingTemplate(await routingService.templateData(), { rows: results, fileName: name });
      toast.success(`${strategies.length} release strateg(ies) downloaded. Edit the file and use Upload Excel to save the changes.`);
    } catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  const add = async () => {
    const err = validateRoutingHeader(h) || validateRoutingLevel({ approverId, amount }, levels);
    if (err) { toast.warning(err); return; }
    if (levels.length === 0 && !saved) {
      // Legacy AddGridRow(): if a strategy already exists it is loaded instead of starting a new one
      setBusy('add');
      try {
        const existing = await routingService.search(h);
        if (existing) { showSaved(existing); toast.warning(`A release strategy already exists (Routing ID : ${existing.routingId}). Use Change Release Strategy to change it.`); return; }
      } catch (e) { toast.error(e); return; } finally { setBusy(null); }
    }
    setLevels((ls) => [...ls, {
      level: ls.length + 1, approverId: Number(approverId), approver: label(lk.approvers, approverId).split(' · ')[0], amount: amount === '' ? 0 : Number(amount),
      business: label(lk.businesses, h.businessId), ou: label(lk.ous, h.ouId), prGroup: label(lk.depts, h.prgId),
      docTypeName: label(lk.docTypes, h.docType), budgetName: label(lk.budgets, h.budget),
    }]);
    setAmount(''); setApproverId('');
  };

  // Addition / deletion of an approver re-sequences the LEVEL column automatically (1, 2, 3 …).
  const reseq = (ls) => ls.map((l, x) => ({ ...l, level: x + 1 }));
  const removeRow = (i) => setLevels((ls) => reseq(ls.filter((_, x) => x !== i)));
  const moveRow = (i, dir) => setLevels((ls) => { const j = i + dir; if (j < 0 || j >= ls.length) return ls; const next = [...ls]; [next[i], next[j]] = [next[j], next[i]]; return reseq(next); });
  const setRowAmount = (i, v) => setLevels((ls) => ls.map((l, x) => (x === i ? { ...l, amount: v } : l)));

  // Approver popup result. mode 'change' replaces the approver of levels[index]; mode 'insert' adds a new level at index (0-based) and re-sequences.
  const onPick = (a) => {
    if (!picker) return;
    const row = { approverId: Number(a.value), approver: (a.name || a.label || '').split(' · ')[0], approverActive: a.approverActive !== false, ...(a.amount === undefined ? {} : { amount: a.amount }) };
    setLevels((ls) => {
      if (picker.mode === 'change') return ls.map((l, x) => (x === picker.index ? { ...l, ...row } : l));
      const base = levels[0] || {};
      const fresh = { level: 0, amount: 0, business: base.business, ou: base.ou, prGroup: base.prGroup, docTypeName: base.docTypeName, budgetName: base.budgetName, ...row };
      const next = [...ls]; next.splice(picker.index, 0, fresh); return reseq(next);
    });
    setPicker(null);
  };
  const excludeIds = (skipIndex) => levels.filter((_, x) => x !== skipIndex).map((l) => l.approverId);

  const save = async () => {
    if (!levels.length) { toast.warning('Please add at least one approval level and try again.'); return; }
    if (levels.some((l) => String(l.amount).trim() !== '' && (Number.isNaN(Number(l.amount)) || Number(l.amount) < 0))) { toast.warning('Please enter a valid DoA limit (Rs. Lacs) for every level.'); return; }
    const payload = levels.map((l) => ({ level: l.level, approverId: l.approverId, amount: Number(l.amount || 0) }));
    if (editing) {
      if (!(await confirm({ title: 'Save changes', message: `Replace the approval levels of Routing ID ${routingId} with these ${levels.length} level(s)? The previous levels stay in Routing Logs. ${options?.administrator ? 'NFAs of this strategy that are still in approval get the changed approvers too.' : 'NFAs that exist already keep their approvers.'}`, confirmText: 'Save', tone: 'primary' }))) return;
      setBusy('save');
      try {
        const res = await routingService.update(routingId, payload);
        toast.success(res?.message || 'Release strategy updated.');
        const fresh = await routingService.search(h);
        if (fresh) showSaved(fresh);
        refreshList();
      } catch (e) { toast.error(e); } finally { setBusy(null); }
      return;
    }
    if (!(await confirm({ title: 'Save release strategy', message: `Save ${levels.length} approval level(s) for this combination?`, confirmText: 'Save', tone: 'primary' }))) return;
    setBusy('save');
    try {
      const res = await routingService.create({ ...h, lineId: h.lineId ? Number(h.lineId) : null }, payload);
      setRoutingId(res.routingId); setIdText(String(res.routingId)); setSaved(true); setOriginal(levels);
      toast.success(`Routing created successfully. Routing ID : ${res.routingId}`);
      refreshList();
    } catch (e) { toast.error(e.message || 'Error creating routing data and try again'); } finally { setBusy(null); }
  };

  const clearForm = () => { setH({ ...EMPTY_HEADER, businessId: defaultBusiness }); closeStrategy(); };
  const reset = async () => { if (!(await mayLeave())) return; clearForm(); setResults(null); setListFilter(null); };
  const cancelEdit = () => { setLevels(original); setEditing(false); setAmount(''); setApproverId(''); };

  const remove = async () => {
    if (!Number(routingId)) { toast.warning('Please search a saved release strategy first.'); return; }
    if (!(await confirm({ title: 'Delete release strategy', message: `Deactivate routing ID ${routingId}? New NFAs of this type will no longer find a release strategy.`, confirmText: 'Delete' }))) return;
    setBusy('delete');
    try { await routingService.remove(routingId); toast.success(`Routing ID : ${routingId} deleted successfully.`); clearForm(); refreshList(); }
    catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  const template = async () => {
    setBusy('template');
    try { await downloadRoutingTemplate(await routingService.templateData()); toast.success('Blank template downloaded.'); }
    catch (e) { toast.error(e); } finally { setBusy(null); }
  };

  const refreshAfterSwitch = async () => {
    if (saved && !validateRoutingHeader(h)) { try { const r = await routingService.search(h); if (r) showSaved(r); } catch { /* keep the current view */ } }
    refreshList();
  };

  const copySource = saved ? {
    routingId, header: { ...h }, levels: original,
    summary: [label(lk.businesses, h.businessId), label(lk.ous, h.ouId), label(lk.depts, h.prgId), label(lk.docTypes, h.docType), label(lk.budgets, h.budget),
      h.lineId ? `Line ${label(lk.lines, h.lineId)}` : 'no line', `${original.length} level(s)`].filter(Boolean).join(' · '),
  } : null;

  return (
    <div className="container-fluid nfa-page">
      <PageHeader icon="fa-solid fa-route" title="Release Strategy" subtitle="Define approval levels per business, OU, department, document type, line and plan"
        breadcrumb={['Administration', 'Release Strategy']} />

      {/* Stays below the top bar while the page scrolls. */}
      <div className="card nfa-card nfa-routing-bar mb-3">
        <div className="card-body">
          <LoadingButton loading={busy === 'template'} className="btn btn-outline-success" icon="fa-regular fa-file-excel" onClick={template}>Download Blank Template</LoadingButton>
          <button className="btn btn-outline-success" onClick={() => setModal('upload')} disabled={!canEdit}><i className="fa-solid fa-file-arrow-up me-1" />Upload Excel</button>
          <span className="me-auto">
            {saved && !editing && <span className="nfa-status nfa-status-success"><i className="fa-solid fa-database" />Saved · ID {routingId}</span>}
            {editing && <span className="nfa-status nfa-status-warning"><i className="fa-regular fa-pen-to-square" />Changing · ID {routingId}</span>}
            {!saved && levels.length > 0 && <span className="nfa-status nfa-status-warning"><i className="fa-regular fa-pen-to-square" />Unsaved</span>}
          </span>
          <button className="btn btn-outline-primary" onClick={() => setModal('swap')} disabled={!canEdit}><i className="fa-solid fa-right-left me-1" />Switch Approver</button>
          <LoadingButton loading={busy === 'save'} icon="fa-regular fa-floppy-disk" onClick={save} disabled={(saved && !editing) || !levels.length || !canEdit}>Save</LoadingButton>
          <LoadingButton loading={busy === 'delete'} icon="fa-regular fa-trash-can" className="btn btn-outline-danger" onClick={remove} disabled={!routingId || editing || perms.canDelete === false}>Delete</LoadingButton>
        </div>
      </div>

      <div className="card nfa-card mb-3">
        <div className="card-body">
          <div className="row g-3">
            <div className="col-12 col-sm-6 col-xl-4"><FormField label="Business" required><SelectInput value={h.businessId} onChange={setHeader('businessId')} options={lk.businesses} placeholder="SELECT" /></FormField></div>
            {/* OU and Line share one column: Line sits next to OU in the space OU used to occupy alone. */}
            <div className="col-12 col-sm-6 col-xl-4">
              <div className="row g-2">
                <div className="col-7"><FormField label="OU" required><SelectInput value={h.ouId} onChange={setHeader('ouId')} options={lk.ous} disabled={!h.businessId} placeholder="SELECT" /></FormField></div>
                <div className="col-5"><FormField label="Line"><SelectInput value={h.lineId} onChange={setHeader('lineId')} options={lineOptions} disabled={!h.ouId} placeholder={lineOptions.length ? 'No line' : 'No lines'} /></FormField></div>
              </div>
            </div>
            <div className="col-12 col-sm-6 col-xl-4"><FormField label="Department" required><SelectInput value={h.prgId} onChange={setHeader('prgId')} options={lk.depts} disabled={!h.ouId} placeholder="SELECT" /></FormField></div>
            <div className="col-12 col-sm-6 col-xl-4"><FormField label="Document Type" required><SelectInput value={h.docType} onChange={setHeader('docType')} options={lk.docTypes} placeholder="SELECT" /></FormField></div>
            <div className="col-12 col-sm-6 col-xl-4"><FormField label="Plan" required><SelectInput value={h.budget} onChange={setHeader('budget')} options={lk.budgets} placeholder="SELECT" /></FormField></div>
            <div className="col-12 col-sm-6 col-xl-4"><FormField label="Routing ID" htmlFor="rt-id">
              <input id="rt-id" className="form-control" inputMode="numeric" autoComplete="off" maxLength={12} value={idText} placeholder="Search with the Routing ID alone"
                onChange={(e) => setIdText(e.target.value.replace(/\D/g, ''))} onKeyDown={(e) => { if (e.key === 'Enter') search(); }} />
            </FormField></div>
          </div>

          {/* Approver and DoA Limit on one line, then Add Level — composing a new strategy. In Edit mode, approvers are
              changed / added from the grid with the approver list, so this composer is hidden. */}
          {!saved && (
          <div className="nfa-upload-box mt-3 mb-0">
            <div className="row g-3 align-items-end">
              <div className="col-12 col-lg-6"><FormField label="Approver" required help="OU / unit approvers of the OU and universal approvers; each approver only once">
                <SelectInput value={approverId} onChange={setApproverId} options={approverOptions} disabled={!canAddLevels || !h.ouId} placeholder={h.ouId ? 'SELECT' : 'Select OU first'} />
              </FormField></div>
              <div className="col-12 col-sm-6 col-lg-3"><FormField label="DoA Limit (Rs. Lacs)" htmlFor="rt-doa" help="Leave empty for 0">
                <input id="rt-doa" className="form-control" inputMode="decimal" placeholder="Amount in Lacs" value={amount} disabled={!canAddLevels}
                  onChange={(e) => setAmount(sanitizeNumber(e.target.value))} onKeyDown={(e) => { if (e.key === 'Enter') add(); }} />
              </FormField></div>
              <div className="col-12 col-sm-6 col-lg-3 nfa-routing-add">
                <LoadingButton loading={busy === 'add'} icon="fa-solid fa-plus" className="btn btn-outline-primary w-100" onClick={add} disabled={!canAddLevels || !canEdit}>Add Level</LoadingButton>
              </div>
            </div>
          </div>
          )}

          {/* Search needs only Business + OU. */}
          <div className="nfa-routing-actions justify-content-end mt-3">
            <LoadingButton loading={busy === 'search'} icon="fa fa-search" className="btn btn-outline-secondary" onClick={search}
              title="Routing ID alone, or Business and OU; Department, Document Type, Line and Plan narrow the list">Search</LoadingButton>
            <button className="btn btn-outline-secondary" onClick={reset} disabled={!!busy}><i className="fa-solid fa-rotate-left me-1" />Reset</button>
          </div>
        </div>
      </div>

      {results && (
        <div className="card nfa-card mb-3">
          <div className="card-header d-flex flex-wrap gap-2 justify-content-between align-items-center">
            <span><i className="fa-solid fa-list me-2" />Search results <span className="text-body-secondary small">· {strategies.length} strateg{strategies.length === 1 ? 'y' : 'ies'}, {results.length} level row(s)</span></span>
            <LoadingButton loading={busy === 'download'} className="btn btn-sm btn-outline-success" icon="fa-regular fa-file-excel" onClick={downloadList} disabled={!results.length}>
              Download Excel
            </LoadingButton>
          </div>
          <div className="card-body p-0">
            <DataTable rows={strategies} pageSize={10} rowKey={(r) => r.routingId}
              emptyTitle="No release strategies" emptyMessage="Nothing matches the selected Business / OU and filters. Add approvers level by level to create one." emptyIcon="fa-solid fa-route"
              columns={[
                { key: 'routingId', header: 'Routing ID', render: (r) => {
                  const inactive = r.levels.some((l) => l.approverActive === false);
                  return <span className="d-inline-flex align-items-center gap-2">
                    <span className={String(r.routingId) === String(routingId) ? 'fw-bold text-primary' : 'fw-semibold'}>{r.routingId}</span>
                    {inactive && <span className="badge text-bg-danger" title="This release strategy has an inactive approver and cannot be used until it is fixed">Inactive</span>}
                  </span>; } },
                { key: 'prGroup', header: 'Department' },
                { key: 'docTypeName', header: 'Document Type' },
                { key: 'line', header: 'Line', render: (r) => r.line || '—' },
                { key: 'budgetName', header: 'Plan', hideOnMobile: true },
                { key: 'approvers', header: 'Approvers (level · DoA Lacs)', sortable: false, render: (r) => <div>{r.levels.map((l) => (
                  <div key={l.level} className="small d-flex align-items-center gap-2">
                    <StatusDot active={l.approverActive !== false} />
                    <span className={l.approverActive === false ? 'text-danger' : ''}>L{l.level} · {l.approver}{l.approverActive === false ? ' (inactive)' : ''} · {formatLacs(l.amount)}</span>
                  </div>))}</div> },
                { key: 'open', header: '', sortable: false, className: 'text-end', render: (r) => (
                  <button className="btn btn-sm btn-outline-primary" onClick={() => openStrategy(r)} disabled={editing}><i className="fa-regular fa-folder-open me-1" />Open</button>) },
              ]} />
          </div>
        </div>
      )}

      <div className="card nfa-card">
        <div className="card-header d-flex flex-wrap gap-2 justify-content-between align-items-center">
          <span><i className="fa-solid fa-layer-group me-2" />Approval levels</span>
          <div className="d-flex flex-wrap gap-2 align-items-center">
            {saved && !editing && <>
              <button className="btn btn-sm btn-outline-primary" onClick={() => setEditing(true)} disabled={!canEdit}><i className="fa-regular fa-pen-to-square me-1" />Change Release Strategy</button>
              <button className="btn btn-sm btn-outline-primary" onClick={() => setModal('copy')} disabled={!canEdit}><i className="fa-regular fa-copy me-1" />Copy Release Strategy</button>
              <button className="btn btn-sm btn-outline-secondary" onClick={() => setModal('logs')}><i className="fa-solid fa-clock-rotate-left me-1" />Routing Logs</button>
            </>}
            {editing && <button className="btn btn-sm btn-outline-primary" onClick={() => setPicker({ mode: 'insert', index: levels.length })}><i className="fa-solid fa-user-plus me-1" />Add Approver</button>}
            {editing && <button className="btn btn-sm btn-light" onClick={cancelEdit}><i className="fa-solid fa-xmark me-1" />Cancel</button>}
          </div>
        </div>
        <div className="card-body p-0">
          <DataTable rows={levels} searchable={false} pageSize={20} rowKey={(r) => `${r.approverId}-${levels.filter((l) => l.approverId === r.approverId).indexOf(r)}`}
            emptyTitle="No approval levels" emptyMessage="Search with Business and OU and Open a strategy from the list, or select the full combination and Add approvers level by level." emptyIcon="fa-solid fa-route"
            columns={[
              { key: 'status', header: 'Status', sortable: false, className: 'text-center', render: (r) => <StatusDot active={r.approverActive !== false} /> },
              { key: 'level', header: 'Level', className: 'text-nowrap', sortable: false, render: (r) => (
                <span className="d-inline-flex align-items-center gap-1">
                  <span className="nfa-level">L-{String(r.level).padStart(2, '0')}</span>
                  {canAddLevels && canEdit && <>
                    <button type="button" className="btn btn-sm btn-outline-secondary py-0 px-1" title="Move up" aria-label={`Move ${r.approver} up`} disabled={r.level === 1} onClick={() => moveRow(levels.indexOf(r), -1)}><i className="fa-solid fa-arrow-up" /></button>
                    <button type="button" className="btn btn-sm btn-outline-secondary py-0 px-1" title="Move down" aria-label={`Move ${r.approver} down`} disabled={r.level === levels.length} onClick={() => moveRow(levels.indexOf(r), 1)}><i className="fa-solid fa-arrow-down" /></button>
                  </>}
                </span>) },
              { key: 'approver', header: 'Approver', sortable: false, render: (r) => (
                <span className="d-inline-flex align-items-center gap-2">
                  <span className={`fw-semibold ${r.approverActive === false ? 'text-danger' : ''}`}>{r.approver}{r.approverActive === false ? ' (inactive)' : ''}</span>
                  {editing && <button className="btn btn-sm btn-link p-0 text-decoration-none" title="Change approver"
                    onClick={() => setPicker({ mode: 'change', index: levels.indexOf(r) })}><i className="fa-solid fa-pen-to-square" /></button>}
                </span>) },
              { key: 'business', header: 'Business', hideOnMobile: true, sortable: false },
              { key: 'ou', header: 'OU', sortable: false },
              { key: 'prGroup', header: 'Department', hideOnMobile: true, sortable: false },
              { key: 'docTypeName', header: 'Document Type', sortable: false },
              { key: 'budgetName', header: 'Plan', hideOnMobile: true, sortable: false },
              { key: 'amount', header: 'DoA Limit (Lacs)', className: 'text-end', sortable: false, render: (r, i) => (canAddLevels
                ? <input className="form-control form-control-sm text-end ms-auto" style={{ maxWidth: 130 }} inputMode="decimal" value={r.amount}
                    onChange={(e) => setRowAmount(levels.indexOf(r), sanitizeNumber(e.target.value))} aria-label={`DoA limit level ${r.level}`} />
                : formatLacs(r.amount)) },
              { key: 'act', header: '', sortable: false, className: 'text-end', render: (r) => (
                <span className="d-inline-flex gap-1 justify-content-end">
                  {editing && <button className="btn btn-sm btn-outline-primary" title="Insert an approver above this level"
                    onClick={() => setPicker({ mode: 'insert', index: levels.indexOf(r) })}><i className="fa-solid fa-arrow-up-from-bracket" /></button>}
                  <button className="btn btn-sm btn-outline-danger" title="Remove" disabled={!canAddLevels} onClick={() => removeRow(levels.indexOf(r))}><i className="fa-solid fa-xmark" /></button>
                </span>
              ) },
            ]} />
        </div>
      </div>

      <SwitchApproverModal show={modal === 'swap'} onClose={() => setModal(null)} onApplied={refreshAfterSwitch} />
      <RoutingLogsModal routingId={modal === 'logs' ? routingId : null} onClose={() => setModal(null)} />
      {modal === 'copy' && copySource && (
        <CopyStrategyModal source={copySource} lookups={lk} onClose={() => setModal(null)}
          onCopied={(target, newId) => { setModal(null); closeStrategy(); setH({ ...EMPTY_HEADER, ...target });
            toast.info(`Search the new combination to view Routing ID ${newId}.`); }} />
      )}
      <RoutingUploadModal show={modal === 'upload'} onClose={() => setModal(null)} onSaved={refreshAfterSwitch} />
      <ApproverPickModal show={!!picker} approvers={lk.approvers} askDoa={isDoa} amount={picker?.mode === 'change' ? levels[picker.index]?.amount : ''}
        excludeIds={picker ? excludeIds(picker.mode === 'change' ? picker.index : -1) : []}
        title={picker?.mode === 'change' ? `Change approver · Level ${picker.index + 1}` : `Add approver · at Level ${(picker?.index ?? 0) + 1}`}
        onPick={onPick} onClose={() => setPicker(null)} />
    </div>
  );
}
